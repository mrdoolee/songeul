using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Songeul.App.Views;

/// <summary>
/// 앱 문서(사용 설명서·고지·제작자 안내)를 읽기 좋은 FlowDocument로 바꾼다.
/// 우리 문서가 쓰는 만큼만 읽는다: # 제목, ## 절, ### 소제목, 번호·글머리 목록(한 단계 들여쓰기), 표, 문단, **굵게**, `코드`, [글](https://…).
/// </summary>
public static partial class MarkdownDocument
{
    /// <summary>이 제목의 절은 맨 위에서 눈에 띄게(주황 상자) 보인다.</summary>
    public const string ImportantHeading = "꼭 기억해 주세요";

    private static readonly Brush Ink = Frozen(0x0F, 0x17, 0x2A);
    private static readonly Brush Ink2 = Frozen(0x33, 0x41, 0x55);
    private static readonly Brush Ink3 = Frozen(0x64, 0x74, 0x8B);
    private static readonly Brush Line = Frozen(0xE2, 0xE8, 0xF0);
    private static readonly Brush BlueStrong = Frozen(0x1E, 0x4F, 0x94);
    private static readonly Brush CodeBg = Frozen(0xF1, 0xF5, 0xF9);
    private static readonly Brush HeadBg = Frozen(0xF8, 0xFA, 0xFC);
    private static readonly Brush WarnBg = Frozen(0xFF, 0xF8, 0xEC);
    private static readonly Brush WarnLine = Frozen(0xF0, 0xC2, 0x7A);
    private static readonly Brush WarnInk = Frozen(0x92, 0x40, 0x0E);

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    [GeneratedRegex(@"^(\s*)(\d+\.|[-*])\s+(.*)$")]
    private static partial Regex ListLine();

    [GeneratedRegex(@"\*\*(.+?)\*\*|`([^`]+)`|\[([^\]]+)\]\((https?://[^)\s]+)\)")]
    private static partial Regex Inline();

    /// <summary>표의 칸 구분(앞에 \가 붙은 |는 글자).</summary>
    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellSplit();

    [GeneratedRegex(@"^:?-+:?$")]
    private static partial Regex SeparatorCell();

    public static FlowDocument Build(string markdown)
    {
        var doc = new FlowDocument
        {
            FontFamily = new FontFamily("Malgun Gothic"),
            FontSize = 14,
            LineHeight = 23,
            Foreground = Ink2,
            PagePadding = new Thickness(30, 22, 30, 28),
            ColumnWidth = double.PositiveInfinity,
            TextAlignment = TextAlignment.Left,
        };
        BlockCollection target = doc.Blocks;
        var paragraph = new List<string>();
        List? list = null;
        var listOrdered = false;
        ListItem? lastItem = null;
        ListItem? lastNested = null;   // 바로 위 항목 안 글머리 목록의 마지막 항목
        var nestedIndent = 0;
        var blankInList = false;       // 목록 안 빈 줄(다음 항목이 오면 같은 목록을 잇는다)
        var table = new List<string[]>();
        var tableLines = 0;            // 이 표에서 읽은 줄 수(구분 줄 포함)

        void FlushParagraph()
        {
            if (paragraph.Count == 0) return;
            var p = new Paragraph { Margin = new Thickness(0, 4, 0, 8) };
            AddInline(p.Inlines, string.Join(" ", paragraph));
            target.Add(p);
            paragraph.Clear();
        }

        void FlushList()
        {
            list = null;
            lastItem = null;
            lastNested = null;
            blankInList = false;
        }

        void FlushTable()
        {
            if (table.Count == 0) return;
            target.Add(BuildTable(table));
            table.Clear();
            tableLines = 0;
        }

        void FlushAll()
        {
            FlushParagraph();
            FlushList();
            FlushTable();
        }

        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                FlushParagraph();
                FlushTable();
                if (list is not null) blankInList = true;
                continue;
            }
            if (line.TrimStart().StartsWith('|'))
            {
                FlushParagraph();
                FlushList();
                var cells = Cells(line);
                // 표의 둘째 줄(머리 바로 다음)일 때만 구분 줄로 보고 건너뛴다. 본문의 대시 행은 남긴다.
                var separator = ++tableLines == 2 && cells.All(c => SeparatorCell().IsMatch(c));
                if (separator) continue;
                table.Add(cells);
                continue;
            }
            FlushTable();
            if (line.StartsWith("# "))
            {
                FlushAll();
                target = doc.Blocks;
                var title = new Paragraph { FontSize = 21, FontWeight = FontWeights.Bold, Foreground = Ink, Margin = new Thickness(0, 0, 0, 6) };
                AddInline(title.Inlines, line[2..].Trim());
                target.Add(title);
                continue;
            }
            if (line.StartsWith("## "))
            {
                FlushAll();
                var text = line[3..].Trim();
                var important = text == ImportantHeading;
                var first = doc.Blocks.Count == 0;   // 문서 맨 앞 절은 위 구분선 없이 시작한다
                var section = new Section
                {
                    Margin = new Thickness(0, first ? 0 : 14, 0, 0),
                    Padding = important ? new Thickness(18, 6, 18, 10) : new Thickness(0),
                    Background = important ? WarnBg : null,
                    BorderBrush = important ? WarnLine : Line,
                    BorderThickness = important ? new Thickness(1) : first ? new Thickness(0) : new Thickness(0, 1, 0, 0),
                };
                var heading = new Paragraph
                {
                    FontSize = 16.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = important ? WarnInk : Ink,
                    Margin = new Thickness(0, important ? 6 : first ? 0 : 14, 0, 6),
                };
                AddInline(heading.Inlines, text);
                section.Blocks.Add(heading);
                doc.Blocks.Add(section);
                target = section.Blocks;
                continue;
            }
            if (line.StartsWith("### "))
            {
                FlushAll();
                var sub = new Paragraph { FontSize = 14.5, FontWeight = FontWeights.Bold, Foreground = BlueStrong, Margin = new Thickness(0, 12, 0, 4) };
                AddInline(sub.Inlines, line[4..].Trim());
                target.Add(sub);
                continue;
            }
            if (ListLine().Match(line) is { Success: true } m)
            {
                FlushParagraph();
                blankInList = false;
                var indent = m.Groups[1].Value.Length;
                var nested = indent >= 2;
                var ordered = char.IsDigit(m.Groups[2].Value[0]);
                var item = new ListItem();
                var p = new Paragraph { Margin = new Thickness(0, 2, 0, 2) };
                AddInline(p.Inlines, m.Groups[3].Value);
                item.Blocks.Add(p);
                if (nested && lastItem is not null)
                {
                    // 한 단계 들여쓴 줄은 바로 위 항목 안의 하위 목록이 된다(번호 목록이면 번호를, 시작 번호도 지킨다).
                    var marker = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc;
                    if (lastItem.Blocks.LastBlock is not List inner || inner.MarkerStyle != marker)
                    {
                        inner = new List { MarkerStyle = marker, Margin = new Thickness(0, 2, 0, 4), Padding = new Thickness(ordered ? 24 : 18, 0, 0, 0) };
                        if (ordered && int.TryParse(m.Groups[2].Value.TrimEnd('.'), out var innerStart) && innerStart > 1) inner.StartIndex = innerStart;
                        lastItem.Blocks.Add(inner);
                    }
                    inner.ListItems.Add(item);
                    lastNested = item;
                    nestedIndent = indent;
                    continue;
                }
                if (list is null || listOrdered != ordered)
                {
                    listOrdered = ordered;
                    list = new List
                    {
                        MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                        Margin = new Thickness(0, 4, 0, 8),
                        Padding = new Thickness(ordered ? 24 : 18, 0, 0, 0),
                    };
                    // 3.으로 시작하면 3부터 센다.
                    if (ordered && int.TryParse(m.Groups[2].Value.TrimEnd('.'), out var start) && start > 1) list.StartIndex = start;
                    target.Add(list);
                }
                list.ListItems.Add(item);
                lastItem = item;
                lastNested = null;
                continue;
            }
            if (lastItem is not null && raw.StartsWith("  "))
            {
                // 목록 항목이 다음 줄로 이어진다: 하위 글머리보다 깊게 들여쓴 줄은 그 하위 항목에, 아니면 위 항목에 붙인다.
                var indent = raw.Length - raw.TrimStart().Length;
                var owner = lastNested is not null && indent >= nestedIndent + 2 ? lastNested : lastItem;
                if (!blankInList && owner.Blocks.LastBlock is Paragraph last)
                    AddInline(last.Inlines, " " + line.Trim());
                else
                {
                    // 빈 줄 뒤나 하위 목록 뒤에 이어지는 글은 그 항목 안의 새 문단이 된다.
                    var more = new Paragraph { Margin = new Thickness(0, 4, 0, 2) };
                    AddInline(more.Inlines, line.Trim());
                    owner.Blocks.Add(more);
                    if (owner == lastItem) lastNested = null;
                }
                blankInList = false;
                continue;
            }
            FlushList();
            paragraph.Add(line.Trim());
        }
        FlushAll();
        return doc;
    }

    /// <summary>표 한 줄의 칸: 양 끝 구분자만 하나씩 떼고, \| 아닌 |에서만 나눈다(빈 칸도 칸으로 둔다).</summary>
    private static string[] Cells(string line)
    {
        var body = line.Trim();
        if (body.StartsWith('|')) body = body[1..];
        if (body.EndsWith('|') && !body.EndsWith("\\|")) body = body[..^1];
        return CellSplit().Split(body).Select(c => c.Replace("\\|", "|").Trim()).ToArray();
    }

    private static Table BuildTable(List<string[]> rows)
    {
        var columns = rows.Max(r => r.Length);
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 6, 0, 10), BorderBrush = Line, BorderThickness = new Thickness(1, 1, 0, 0) };
        for (var i = 0; i < columns; i++) table.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        for (var r = 0; r < rows.Count; r++)
        {
            var row = new TableRow { Background = r == 0 ? HeadBg : null };
            for (var c = 0; c < columns; c++)
            {
                var p = new Paragraph { Margin = new Thickness(0), FontSize = 13, LineHeight = 20 };
                if (r == 0)
                {
                    p.FontWeight = FontWeights.SemiBold;
                    p.Foreground = Ink;
                }
                AddInline(p.Inlines, c < rows[r].Length ? rows[r][c] : "");
                row.Cells.Add(new TableCell(p) { Padding = new Thickness(10, 7, 10, 7), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 1) });
            }
            group.Rows.Add(row);
        }
        table.RowGroups.Add(group);
        return table;
    }

    private static void AddInline(InlineCollection inlines, string text)
    {
        var at = 0;
        foreach (Match m in Inline().Matches(text))
        {
            if (m.Index > at) inlines.Add(new Run(text[at..m.Index]));
            if (m.Groups[1].Success)
                inlines.Add(new Run(m.Groups[1].Value) { FontWeight = FontWeights.SemiBold, Foreground = Ink });
            else if (m.Groups[2].Success)
                inlines.Add(new Run(m.Groups[2].Value) { FontFamily = new FontFamily("Cascadia Mono, Consolas, Malgun Gothic"), FontSize = 12.5, Background = CodeBg, Foreground = Ink });
            else if (Uri.TryCreate(m.Groups[4].Value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
            {
                var link = new Hyperlink(new Run(m.Groups[3].Value)) { NavigateUri = uri, Foreground = BlueStrong, FontWeight = FontWeights.SemiBold, ToolTip = uri.AbsoluteUri };
                link.RequestNavigate += (_, e) => OpenInBrowser(e.Uri);
                inlines.Add(link);
            }
            else
            {
                // 잘못되었거나 https가 아닌 주소는 링크로 만들지 않고 글로만 둔다.
                inlines.Add(new Run(m.Groups[3].Value));
            }
            at = m.Index + m.Length;
        }
        if (at < text.Length) inlines.Add(new Run(text[at..]));
    }

    /// <summary>앱 안에서 이동하지 않고 기본 브라우저로 연다(https만).</summary>
    internal static void OpenInBrowser(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps) return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // 브라우저를 열지 못해도 앱은 그대로 둔다.
        }
    }
}
