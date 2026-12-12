using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Songeul.Core.Assignments;

namespace Songeul.Core.Matching;

/// <summary>식별 칸 인식 문자열에서 인쇄된 안내 글자를 걷어 내고 값만 꺼낸다. 읽을 수 없으면 null.</summary>
public static partial class FieldParser
{
    private static readonly string[] NameLabels = ["이름", "성명"];

    /// <summary>4–5자리 연속 숫자 중 첫 번째.</summary>
    public static string? StudentNumber(string text)
        => Digits().Matches(text).Select(m => m.Value).FirstOrDefault(v => v.Length is 4 or 5);

    /// <summary>"이름"·"성명" 같은 인쇄 글자와 한글 아닌 글자를 빼고 남은 한글 2–5자.</summary>
    public static string? Name(string text)
    {
        var compact = Whitespace().Replace(text, "");
        foreach (var label in NameLabels)
            if (compact.StartsWith(label, StringComparison.Ordinal)) compact = compact[label.Length..];
        var sb = new StringBuilder();
        foreach (var ch in compact)
            if (ch is >= '가' and <= '힣') sb.Append(ch);
        return sb.Length is >= 2 and <= 5 ? sb.ToString() : null;
    }

    /// <summary>
    /// 학년·반·번호(1–2자리). 인쇄 글자("학년", "반", "번")가 있으면 그 앞 숫자를 쓰고,
    /// 없으면 숫자 덩어리가 하나뿐일 때 그 값을 쓴다.
    /// </summary>
    public static int? SmallNumber(string text, RegionKind kind)
    {
        var compact = Whitespace().Replace(text, "");
        var marked = kind switch
        {
            RegionKind.Grade => GradeMark().Match(compact),
            RegionKind.ClassNo => ClassMark().Match(compact),
            RegionKind.Number => NumberMark().Match(compact),
            _ => Match.Empty,
        };
        if (marked.Success) return Positive(marked.Groups[1].Value);

        var runs = Digits().Matches(compact).Select(m => m.Value).ToList();
        return runs.Count == 1 && runs[0].Length <= 2 ? Positive(runs[0]) : null;
    }

    /// <summary>"학년" 글자 바로 앞의 숫자만 학년으로 읽는다(표시가 없으면 null).</summary>
    public static int? MarkedGrade(string text)
    {
        var m = GradeMark().Match(Whitespace().Replace(text, ""));
        return m.Success ? Positive(m.Groups[1].Value) : null;
    }

    private static int? Positive(string digits)
        => int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"(?<!\d)(\d{1,2})\)?학년")]
    private static partial Regex GradeMark();

    [GeneratedRegex(@"(?<!\d)(\d{1,2})\)?반")]
    private static partial Regex ClassMark();

    [GeneratedRegex(@"(?<!\d)(\d{1,2})\)?번(?!호)")]
    private static partial Regex NumberMark();
}
