using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Songeul.Infrastructure.Tests.Xlsx;

/// <summary>숫자 셀. Format이 있으면 사용자 숫자 서식을 적용한다.</summary>
public sealed record Num(double Value, string? Format = null);

/// <summary>인라인 문자열 셀(공유 문자열 대신).</summary>
public sealed record Inline(string Text);

/// <summary>테스트용 XLSX를 Open XML로 만든다. 셀 값: string(공유 문자열), Inline, Num, double, int, null.</summary>
public sealed class XlsxBuilder
{
    private readonly List<(string Name, object?[][]? Rows)> _sheets = [];

    public XlsxBuilder Sheet(string name, params object?[][] rows)
    {
        _sheets.Add((name, rows));
        return this;
    }

    /// <summary>차트 시트(워크시트가 아닌 탭)를 추가한다.</summary>
    public XlsxBuilder ChartSheet(string name)
    {
        _sheets.Add((name, null));
        return this;
    }

    public MemoryStream Build()
    {
        var stream = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var wb = doc.AddWorkbookPart();
            wb.Workbook = new Workbook(new Sheets());
            var sst = wb.AddNewPart<SharedStringTablePart>();
            sst.SharedStringTable = new SharedStringTable();
            var formats = new List<string>();
            var styles = wb.AddNewPart<WorkbookStylesPart>();

            uint sheetId = 1;
            foreach (var (name, rows) in _sheets)
            {
                if (rows is null)
                {
                    var chart = wb.AddNewPart<ChartsheetPart>();
                    chart.Chartsheet = new Chartsheet(new ChartSheetViews(new ChartSheetView { WorkbookViewId = 0 }));
                    wb.Workbook.Sheets!.AppendChild(new Sheet { Id = wb.GetIdOfPart(chart), SheetId = sheetId++, Name = name });
                    continue;
                }
                var wsPart = wb.AddNewPart<WorksheetPart>();
                var data = new SheetData();
                for (var r = 0; r < rows.Length; r++)
                {
                    var row = new Row { RowIndex = (uint)(r + 1) };
                    for (var c = 0; c < rows[r].Length; c++)
                    {
                        var value = rows[r][c];
                        if (value is null) continue;
                        var cell = new Cell { CellReference = ColumnName(c) + (r + 1).ToString(CultureInfo.InvariantCulture) };
                        switch (value)
                        {
                            case string s:
                                sst.SharedStringTable.AppendChild(new SharedStringItem(new Text(s) { Space = SpaceProcessingModeValues.Preserve }));
                                cell.DataType = CellValues.SharedString;
                                cell.CellValue = new CellValue((sst.SharedStringTable.ChildElements.Count - 1).ToString(CultureInfo.InvariantCulture));
                                break;
                            case Inline inline:
                                cell.DataType = CellValues.InlineString;
                                cell.InlineString = new InlineString(new Text(inline.Text));
                                break;
                            case Num num:
                                cell.CellValue = new CellValue(num.Value.ToString(CultureInfo.InvariantCulture));
                                if (num.Format is not null)
                                {
                                    var idx = formats.IndexOf(num.Format);
                                    if (idx < 0) { formats.Add(num.Format); idx = formats.Count - 1; }
                                    cell.StyleIndex = (uint)(idx + 1);
                                }
                                break;
                            case int i:
                                cell.CellValue = new CellValue(i.ToString(CultureInfo.InvariantCulture));
                                break;
                            case double d:
                                cell.CellValue = new CellValue(d.ToString(CultureInfo.InvariantCulture));
                                break;
                            default:
                                throw new ArgumentException($"지원하지 않는 셀 값: {value.GetType()}");
                        }
                        row.AppendChild(cell);
                    }
                    data.AppendChild(row);
                }
                wsPart.Worksheet = new Worksheet(data);
                wb.Workbook.Sheets!.AppendChild(new Sheet { Id = wb.GetIdOfPart(wsPart), SheetId = sheetId++, Name = name });
            }

            var numFmts = new NumberingFormats();
            var cellXfs = new CellFormats(new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 });
            for (var i = 0; i < formats.Count; i++)
            {
                numFmts.AppendChild(new NumberingFormat { NumberFormatId = (uint)(164 + i), FormatCode = formats[i] });
                cellXfs.AppendChild(new CellFormat { NumberFormatId = (uint)(164 + i), ApplyNumberFormat = true, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 });
            }
            numFmts.Count = (uint)formats.Count;
            cellXfs.Count = (uint)cellXfs.ChildElements.Count;
            styles.Stylesheet = new Stylesheet(
                numFmts,
                new Fonts(new Font()) { Count = 1 },
                new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
                new Borders(new Border()) { Count = 1 },
                new CellStyleFormats(new CellFormat()) { Count = 1 },
                cellXfs);
        }
        stream.Position = 0;
        return stream;
    }

    private static string ColumnName(int index) => ((char)('A' + index)).ToString();
}
