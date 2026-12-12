using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Songeul.Infrastructure.Export;

namespace Songeul.Infrastructure.Xlsx;

/// <summary>
/// 표들을 XLSX로 쓴다. 모든 칸은 텍스트 서식(@)의 문자열이라 학번 앞 0이 남고, 줄바꿈 칸은 자동 줄바꿈한다.
/// 첫 행은 굵게, 첫 행 고정.
/// </summary>
public static class TableXlsxWriter
{
    private const uint TextStyle = 1;
    private const uint HeaderStyle = 2;

    public static void Write(string path, IReadOnlyList<ExportTable> tables)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        using (var stream = File.Create(temp))
            Write(stream, tables);
        File.Move(temp, path, overwrite: true);
    }

    public static void Write(Stream output, IReadOnlyList<ExportTable> tables)
    {
        using var doc = SpreadsheetDocument.Create(output, SpreadsheetDocumentType.Workbook);
        var wb = doc.AddWorkbookPart();
        wb.Workbook = new Workbook(new Sheets());
        AddStyles(wb);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        uint id = 1;
        foreach (var t in tables)
        {
            var name = ResultExport.Sheet(t.Name);
            for (var n = 2; !used.Add(name); n++) name = ResultExport.Sheet(t.Name, $"({n})");
            var rows = new List<Row> { Row(1, t.Header, HeaderStyle) };
            for (var r = 0; r < t.Rows.Count; r++) rows.Add(Row((uint)(r + 2), t.Rows[r], TextStyle));
            var widths = Enumerable.Range(0, t.Header.Count).Select(c =>
                Math.Clamp(new[] { t.Header[c] }.Concat(t.Rows.Select(r => c < r.Count ? r[c] : "")).Max(v => Width(v)), 8, 60)).ToList();
            var columns = new Columns(widths.Select((w, i) => new Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = w, CustomWidth = true, Style = TextStyle }));
            var part = wb.AddNewPart<WorksheetPart>();
            var views = new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 });
            part.Worksheet = new Worksheet(views, columns, new SheetData(rows));
            wb.Workbook.Sheets!.AppendChild(new Sheet { Id = wb.GetIdOfPart(part), SheetId = id++, Name = name });
        }
    }

    private static double Width(string value)
    {
        var longest = value.Split('\n').Max(line => line.Sum(ch => ch > 0x2E80 ? 2.0 : 1.1));
        return longest + 2;
    }

    public static string Column(int index)
    {
        var name = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) name = (char)('A' + (n - 1) % 26) + name;
        return name;
    }

    private static Row Row(uint rowIndex, IReadOnlyList<string> values, uint style)
    {
        var row = new Row { RowIndex = rowIndex };
        for (var c = 0; c < values.Count; c++)
            row.AppendChild(new Cell
            {
                CellReference = Column(c) + rowIndex.ToString(CultureInfo.InvariantCulture),
                DataType = CellValues.InlineString,
                InlineString = new InlineString(new Text(XmlSafe(values[c].Replace("\r\n", "\n"))) { Space = SpaceProcessingModeValues.Preserve }),
                StyleIndex = style,
            });
        return row;
    }

    /// <summary>
    /// XML에 쓸 수 없는 글자(제어 문자, 짝 없는 서로게이트 등)를 뺀다. OCR 결과나 붙여 넣은 답에 섞여 있어도
    /// 파일 저장이 멈추지 않게 한다. 줄바꿈·탭은 남긴다.
    /// </summary>
    public static string XmlSafe(string value)
    {
        System.Text.StringBuilder? clean = null;
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (char.IsHighSurrogate(ch) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                clean?.Append(ch).Append(value[i + 1]);
                i++;
            }
            else if (System.Xml.XmlConvert.IsXmlChar(ch))
                clean?.Append(ch);
            else
                clean ??= new System.Text.StringBuilder(value, 0, i, value.Length);
        }
        return clean?.ToString() ?? value;
    }

    private static void AddStyles(WorkbookPart wb)
    {
        var styles = wb.AddNewPart<WorkbookStylesPart>();
        var wrapTop = new Alignment { WrapText = true, Vertical = VerticalAlignmentValues.Top };
        styles.Stylesheet = new Stylesheet(
            new Fonts(new Font(), new Font(new Bold())) { Count = 2 },
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
            new Borders(new Border()) { Count = 1 },
            new CellStyleFormats(new CellFormat()) { Count = 1 },
            new CellFormats(
                new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 },
                new CellFormat(wrapTop.CloneNode(true)) { NumberFormatId = 49, ApplyNumberFormat = true, ApplyAlignment = true, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 },
                new CellFormat(wrapTop.CloneNode(true)) { NumberFormatId = 49, ApplyNumberFormat = true, ApplyAlignment = true, FontId = 1, ApplyFont = true, FillId = 0, BorderId = 0, FormatId = 0 })
            { Count = 3 });
    }
}
