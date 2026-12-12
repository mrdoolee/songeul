using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Songeul.Infrastructure.Xlsx;

/// <summary>명단 샘플 XLSX를 만든다. 열은 학년·반·번호·이름 네 개이고 예시 이름은 가상이다. 학번은 앱이 학년·반·번호로 만든다.</summary>
public static class RosterSampleWriter
{
    private const uint HeaderStyle = 2;

    public static readonly IReadOnlyList<string> Headers = ["학년", "반", "번호", "이름"];

    // 학년, 반, 번호, 이름
    private static readonly string[][] Examples =
    [
        ["2", "1", "1", "가상학생1"],
        ["2", "1", "2", "가상학생2"],
        ["2", "10", "1", "가상학생3"],
    ];

    private static readonly string[] Guide =
    [
        "작성 안내",
        "1. [명단] 시트에 학년, 반, 번호, 이름 네 칸을 모두 채웁니다. 한 줄에 한 명입니다.",
        "2. 학년·반·번호는 숫자만 씁니다. 예: 2학년 1반 3번 → 2, 1, 3",
        "3. 학번은 앱이 학년·반·번호로 만듭니다(예: 2학년 1반 3번 → 2103). 자릿수 규칙은 가져올 때 미리보기에서 확인합니다.",
        "4. 학급은 학년·반으로 정합니다(예: 2-1).",
        "5. 예시 3줄(가상 이름)을 지우고 입력한 뒤 앱의 [1단계 학기·명단]에서 가져옵니다.",
    ];

    public static void Write(Stream output)
    {
        using var doc = SpreadsheetDocument.Create(output, SpreadsheetDocumentType.Workbook);
        var wb = doc.AddWorkbookPart();
        wb.Workbook = new Workbook(new Sheets());
        AddStyles(wb);

        var rosterRows = new List<Row> { TextRow(1, [.. Headers], _ => HeaderStyle) };
        for (var i = 0; i < Examples.Length; i++)
            rosterRows.Add(TextRow((uint)(i + 2), Examples[i], _ => 0));
        var columns = new Columns(
            new Column { Min = 1, Max = 3, Width = 8, CustomWidth = true },
            new Column { Min = 4, Max = 4, Width = 16, CustomWidth = true });
        AddSheet(wb, "명단", 1, columns, rosterRows);

        var guideRows = Guide.Select((line, i) => TextRow((uint)(i + 1), [line], _ => i == 0 ? HeaderStyle : 0)).ToList();
        AddSheet(wb, "작성 안내", 2, new Columns(new Column { Min = 1, Max = 1, Width = 90, CustomWidth = true }), guideRows);
    }

    private static void AddSheet(WorkbookPart wb, string name, uint id, Columns columns, List<Row> rows)
    {
        var part = wb.AddNewPart<WorksheetPart>();
        part.Worksheet = new Worksheet(columns, new SheetData(rows));
        wb.Workbook!.Sheets!.AppendChild(new Sheet { Id = wb.GetIdOfPart(part), SheetId = id, Name = name });
    }

    private static Row TextRow(uint rowIndex, string[] values, Func<int, uint> style)
    {
        var row = new Row { RowIndex = rowIndex };
        for (var c = 0; c < values.Length; c++)
        {
            var reference = ((char)('A' + c)).ToString() + rowIndex.ToString(CultureInfo.InvariantCulture);
            var styleIndex = style(c);
            if (values[c].Length == 0)
            {
                if (styleIndex != 0) row.AppendChild(new Cell { CellReference = reference, StyleIndex = styleIndex });
                continue;
            }
            row.AppendChild(new Cell
            {
                CellReference = reference,
                DataType = CellValues.InlineString,
                InlineString = new InlineString(new Text(values[c]) { Space = SpaceProcessingModeValues.Preserve }),
                StyleIndex = styleIndex == 0 ? null : styleIndex,
            });
        }
        return row;
    }

    private static void AddStyles(WorkbookPart wb)
    {
        var styles = wb.AddNewPart<WorkbookStylesPart>();
        styles.Stylesheet = new Stylesheet(
            new Fonts(new Font(), new Font(new Bold())) { Count = 2 },
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
            new Borders(new Border()) { Count = 1 },
            new CellStyleFormats(new CellFormat()) { Count = 1 },
            new CellFormats(
                new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 },
                new CellFormat { NumberFormatId = 49, ApplyNumberFormat = true, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 },
                new CellFormat { NumberFormatId = 49, ApplyNumberFormat = true, FontId = 1, ApplyFont = true, FillId = 0, BorderId = 0, FormatId = 0 })
            { Count = 3 });
    }
}
