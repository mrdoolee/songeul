using System.Globalization;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Songeul.Core.Roster;

namespace Songeul.Infrastructure.Xlsx;

public sealed record RosterSheet(IReadOnlyList<RosterRow> Rows, IReadOnlyList<string> MissingRequiredHeaders, string SheetName);

/// <summary>명단 XLSX를 읽는다. 학번은 문자열로만 다루고, 숫자 셀의 앞자리 0 손실 가능성을 표시한다.</summary>
public static partial class RosterXlsxReader
{
    private enum Field { StudentNumber, Name, Grade, ClassNo, Number, ClassLabel }

    private static readonly Dictionary<string, Field> HeaderAliases = new(StringComparer.Ordinal)
    {
        ["학번"] = Field.StudentNumber,
        ["이름"] = Field.Name,
        ["성명"] = Field.Name,
        ["학년"] = Field.Grade,
        ["반"] = Field.ClassNo,
        ["번호"] = Field.Number,
        ["출석번호"] = Field.Number,
        ["학급"] = Field.ClassLabel,
        ["학반"] = Field.ClassLabel,
    };

    /// <summary>이보다 짧은 일반 숫자 학번은 앞자리 0이 빠졌을 수 있다.</summary>
    private const int MinPlausibleStudentNumberLength = 4;

    public const string MissingNameHeader = "이름";
    public const string MissingIdentityHeader = "학번 또는 학년·반·번호";

    private sealed record CellText(string Text, bool IsGeneralNumber);

    public static RosterSheet Read(Stream xlsx)
    {
        using var doc = SpreadsheetDocument.Open(xlsx, false);
        var wb = doc.WorkbookPart ?? throw new InvalidDataException("통합 문서가 비어 있습니다.");
        var sheets = wb.Workbook?.Sheets?.Elements<Sheet>().ToList() ?? [];
        if (sheets.Count == 0) throw new InvalidDataException("시트가 없습니다.");

        var shared = wb.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        var styles = wb.WorkbookStylesPart?.Stylesheet;

        // 차트 시트 등 워크시트가 아닌 탭은 건너뛴다.
        var worksheets = sheets.Where(s => s.Id?.Value is string id && wb.GetPartById(id) is WorksheetPart).ToList();
        if (worksheets.Count == 0)
            return new RosterSheet([], [MissingNameHeader, MissingIdentityHeader], sheets[0].Name?.Value ?? "");

        foreach (var sheet in worksheets)
        {
            var rows = ReadSheet(wb, sheet, shared, styles);
            var header = rows.FirstOrDefault(r => r.Cells.Count > 0);
            if (header.Cells is null) continue;
            var columns = MapHeader(header.Cells);
            if (columns.ContainsKey(Field.Name))
                return Build(sheet.Name?.Value ?? "", rows.Where(r => r.Index > header.Index).ToList(), columns);
        }

        var firstName = worksheets[0].Name?.Value ?? "";
        var firstRows = ReadSheet(wb, worksheets[0], shared, styles);
        var firstHeader = firstRows.FirstOrDefault(r => r.Cells.Count > 0);
        var missing = new List<string> { MissingNameHeader };
        if (firstHeader.Cells is null || !HasIdentity(MapHeader(firstHeader.Cells))) missing.Add(MissingIdentityHeader);
        return new RosterSheet([], missing, firstName);
    }

    private static RosterSheet Build(string sheetName, List<(int Index, Dictionary<int, CellText> Cells)> dataRows, Dictionary<Field, int> columns)
    {
        if (!HasIdentity(columns))
            return new RosterSheet([], [MissingIdentityHeader], sheetName);

        string? Get(Dictionary<int, CellText> cells, Field f)
            => columns.TryGetValue(f, out var col) && cells.TryGetValue(col, out var v) ? v.Text : null;

        var maxStudentNumberLength = 0;
        if (columns.TryGetValue(Field.StudentNumber, out var snCol))
            maxStudentNumberLength = dataRows.Select(r => r.Cells.TryGetValue(snCol, out var v) ? v.Text.Trim().Length : 0).DefaultIfEmpty(0).Max();

        var result = new List<RosterRow>();
        foreach (var (index, cells) in dataRows)
        {
            var uncertain = columns.TryGetValue(Field.StudentNumber, out var c)
                && cells.TryGetValue(c, out var sn)
                && sn.IsGeneralNumber
                && (sn.Text.Trim().Length < maxStudentNumberLength || sn.Text.Trim().Length < MinPlausibleStudentNumberLength);
            result.Add(new RosterRow(index,
                Get(cells, Field.StudentNumber), Get(cells, Field.Name), Get(cells, Field.Grade),
                Get(cells, Field.ClassNo), Get(cells, Field.Number), Get(cells, Field.ClassLabel), uncertain));
        }
        return new RosterSheet(result, [], sheetName);
    }

    private static bool HasIdentity(Dictionary<Field, int> columns)
        => columns.ContainsKey(Field.StudentNumber)
           || (columns.ContainsKey(Field.Grade) && columns.ContainsKey(Field.ClassNo) && columns.ContainsKey(Field.Number));

    private static Dictionary<Field, int> MapHeader(Dictionary<int, CellText> header)
    {
        var map = new Dictionary<Field, int>();
        foreach (var (col, cell) in header.OrderBy(kv => kv.Key))
        {
            var key = Whitespace().Replace(cell.Text, "");
            if (HeaderAliases.TryGetValue(key, out var field) && !map.ContainsKey(field))
                map[field] = col;
        }
        return map;
    }

    private static List<(int Index, Dictionary<int, CellText> Cells)> ReadSheet(WorkbookPart wb, Sheet sheet, List<string> shared, Stylesheet? styles)
    {
        var part = (WorksheetPart)wb.GetPartById(sheet.Id!);
        var rows = new List<(int, Dictionary<int, CellText>)>();
        var nextRow = 1;
        foreach (var row in part.Worksheet?.Descendants<Row>() ?? [])
        {
            var rowIndex = row.RowIndex?.Value is uint ri ? (int)ri : nextRow;
            nextRow = rowIndex + 1;
            var cells = new Dictionary<int, CellText>();
            var nextCol = 0;
            foreach (var cell in row.Elements<Cell>())
            {
                var col = cell.CellReference?.Value is string reference ? ColumnIndex(reference) : nextCol;
                nextCol = col + 1;
                var text = CellToText(cell, shared, styles);
                if (text is not null && text.Text.Trim().Length > 0) cells[col] = text;
            }
            rows.Add((rowIndex, cells));
        }
        return rows;
    }

    private static CellText? CellToText(Cell cell, List<string> shared, Stylesheet? styles)
    {
        var type = cell.DataType?.Value;
        if (type == CellValues.SharedString)
        {
            return int.TryParse(cell.CellValue?.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var idx) && idx < shared.Count
                ? new CellText(shared[idx], false)
                : null;
        }
        if (type == CellValues.InlineString) return new CellText(cell.InlineString?.InnerText ?? "", false);
        var raw = cell.CellValue?.Text;
        if (raw is null) return null;
        if (type == CellValues.String || type == CellValues.Boolean || type == CellValues.Error) return new CellText(raw, false);

        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return new CellText(raw, false);

        var text = number == Math.Floor(number) && Math.Abs(number) < 1e15
            ? ((long)number).ToString(CultureInfo.InvariantCulture)
            : raw;

        var zeroPad = ZeroPadWidth(cell, styles);
        if (zeroPad > 0 && text.All(char.IsAsciiDigit))
            return new CellText(text.PadLeft(zeroPad, '0'), false);
        return new CellText(text, true);
    }

    /// <summary>"0000"처럼 0만으로 된 사용자 숫자 서식이면 그 길이, 아니면 0.</summary>
    private static int ZeroPadWidth(Cell cell, Stylesheet? styles)
    {
        if (cell.StyleIndex?.Value is not uint styleIndex || styles?.CellFormats is null) return 0;
        var xf = styles.CellFormats.Elements<CellFormat>().ElementAtOrDefault((int)styleIndex);
        if (xf?.NumberFormatId?.Value is not uint fmtId || fmtId < 164) return 0;
        var code = styles.NumberingFormats?.Elements<NumberingFormat>()
            .FirstOrDefault(f => f.NumberFormatId?.Value == fmtId)?.FormatCode?.Value;
        return code is not null && code.Length > 0 && code.All(ch => ch == '0') ? code.Length : 0;
    }

    private static int ColumnIndex(string reference)
    {
        var index = 0;
        foreach (var ch in reference)
        {
            if (!char.IsAsciiLetter(ch)) break;
            index = index * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return index - 1;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
