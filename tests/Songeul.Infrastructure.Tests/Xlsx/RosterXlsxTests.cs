using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Songeul.Infrastructure.Xlsx;

namespace Songeul.Infrastructure.Tests.Xlsx;

public class RosterXlsxTests
{
    private static MemoryStream Sample()
    {
        var ms = new MemoryStream();
        RosterSampleWriter.Write(ms);
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Sample_has_only_grade_class_number_name_columns_in_that_order()
    {
        using var ms = Sample();

        var sheet = RosterXlsxReader.Read(ms);

        Assert.Equal("명단", sheet.SheetName);
        Assert.Empty(sheet.MissingRequiredHeaders);
        Assert.Equal(["학년", "반", "번호", "이름"], RosterSampleWriter.Headers);
        Assert.All(sheet.Rows, r => Assert.Null(r.StudentNumber));
        Assert.Equal([("2", "1", "1"), ("2", "1", "2"), ("2", "10", "1")], sheet.Rows.Select(r => (r.Grade, r.ClassNo, r.Number)));

        ms.Position = 0;
        using var doc = SpreadsheetDocument.Open(ms, false);
        var wb = doc.WorkbookPart!;
        var first = (WorksheetPart)wb.GetPartById(wb.Workbook!.Sheets!.Elements<Sheet>().First().Id!);
        var header = first.Worksheet!.GetFirstChild<SheetData>()!.Elements<Row>().First();
        Assert.Equal(["학년", "반", "번호", "이름"], header.Elements<Cell>().Select(c => c.InnerText));
    }

    [Fact]
    public void Sample_has_guide_sheet()
    {
        using var ms = Sample();
        using var doc = SpreadsheetDocument.Open(ms, false);
        var wb = doc.WorkbookPart!;
        var names = wb.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value);
        Assert.Equal(["명단", "작성 안내"], names);
    }

    [Fact]
    public void Reads_grade_class_number_only_sheet()
    {
        using var xlsx = new XlsxBuilder().Sheet("Sheet1",
            ["학년", "반", "번호", "이름"],
            [2, 2, 1, "가상학생"]).Build();

        var sheet = RosterXlsxReader.Read(xlsx);

        Assert.Empty(sheet.MissingRequiredHeaders);
        var row = Assert.Single(sheet.Rows);
        Assert.Null(row.StudentNumber);
        Assert.Equal(("2", "2", "1", "가상학생"), (row.Grade, row.ClassNo, row.Number, row.Name));
        Assert.Equal(2, row.SourceRow);
    }

    [Fact]
    public void Reads_header_aliases_and_whitespace()
    {
        using var xlsx = new XlsxBuilder().Sheet("명단",
            [" 학번 ", "성 명", "학년", "반", "출석\n번호", "학반"],
            [new Inline("2201"), "가상학생", 2, 2, 1, "2-2"]).Build();

        var sheet = RosterXlsxReader.Read(xlsx);

        Assert.Empty(sheet.MissingRequiredHeaders);
        var row = Assert.Single(sheet.Rows);
        Assert.Equal(("2201", "가상학생", "1", "2-2"), (row.StudentNumber, row.Name, row.Number, row.ClassLabel));
    }

    [Fact]
    public void Picks_sheet_with_name_header()
    {
        using var xlsx = new XlsxBuilder()
            .Sheet("작성 안내", ["작성 안내"], ["이름은 필수입니다."])
            .Sheet("명단", ["학번", "이름"], ["2201", "가상학생"]).Build();

        var sheet = RosterXlsxReader.Read(xlsx);

        Assert.Equal("명단", sheet.SheetName);
        Assert.Single(sheet.Rows);
    }

    [Fact]
    public void Zero_padded_number_format_keeps_leading_zero()
    {
        using var xlsx = new XlsxBuilder().Sheet("명단",
            ["학번", "이름"],
            [new Num(107, "0000"), "가상학생"]).Build();

        var row = Assert.Single(RosterXlsxReader.Read(xlsx).Rows);
        Assert.Equal("0107", row.StudentNumber);
        Assert.False(row.StudentNumberLeadingZeroUncertain);
    }

    [Fact]
    public void General_numeric_short_student_number_is_flagged()
    {
        using var xlsx = new XlsxBuilder().Sheet("명단",
            ["학번", "이름"],
            [107, "가상학생1"],
            [2201, "가상학생2"]).Build();

        var rows = RosterXlsxReader.Read(xlsx).Rows;
        Assert.Equal("107", rows[0].StudentNumber);
        Assert.True(rows[0].StudentNumberLeadingZeroUncertain);
        Assert.Equal("2201", rows[1].StudentNumber);
        Assert.False(rows[1].StudentNumberLeadingZeroUncertain);
    }

    [Fact]
    public void Chart_tab_before_roster_is_skipped()
    {
        using var xlsx = new XlsxBuilder()
            .ChartSheet("차트")
            .Sheet("명단", ["학번", "이름"], ["2201", "가상학생"]).Build();

        var sheet = RosterXlsxReader.Read(xlsx);

        Assert.Equal("명단", sheet.SheetName);
        Assert.Single(sheet.Rows);
    }

    [Fact]
    public void Only_chart_tab_reports_missing_headers()
    {
        using var xlsx = new XlsxBuilder().ChartSheet("차트").Build();
        Assert.Contains("이름", RosterXlsxReader.Read(xlsx).MissingRequiredHeaders);
    }

    [Fact]
    public void Short_general_numeric_ids_are_flagged_even_when_uniform()
    {
        using var xlsx = new XlsxBuilder().Sheet("명단",
            ["학번", "이름"],
            [107, "가상학생1"],
            [108, "가상학생2"]).Build();

        Assert.All(RosterXlsxReader.Read(xlsx).Rows, r => Assert.True(r.StudentNumberLeadingZeroUncertain));
    }

    [Fact]
    public void Missing_name_header_is_reported()
    {
        using var xlsx = new XlsxBuilder().Sheet("명단", ["학번", "학년"], ["2201", 2]).Build();

        var sheet = RosterXlsxReader.Read(xlsx);

        Assert.Contains("이름", sheet.MissingRequiredHeaders);
        Assert.Empty(sheet.Rows);
    }

    [Fact]
    public void Missing_identity_headers_are_reported()
    {
        using var xlsx = new XlsxBuilder().Sheet("명단", ["이름", "학년", "반"], ["가상학생", 2, 2]).Build();

        var sheet = RosterXlsxReader.Read(xlsx);

        Assert.Equal(["학번 또는 학년·반·번호"], sheet.MissingRequiredHeaders);
    }

    [Fact]
    public void Blank_cells_inside_row_are_null()
    {
        using var xlsx = new XlsxBuilder().Sheet("명단",
            ["학번", "이름", "학급"],
            ["2201", null, "2-2"]).Build();

        var row = Assert.Single(RosterXlsxReader.Read(xlsx).Rows);
        Assert.Null(row.Name);
        Assert.Equal("2-2", row.ClassLabel);
    }
}
