using System.Text.RegularExpressions;
using Songeul.Core.Domain;

namespace Songeul.Infrastructure.Ocr;

/// <summary>
/// 외부로 보내는 글(지시문)에 학생 정보나 PC 경로가 섞이지 않았는지 본다. 모든 OCR 요청 직전에 쓴다.
/// </summary>
public static partial class OutboundPolicy
{
    public static string? Check(string text, IEnumerable<RosterEntry> roster)
    {
        // "홍 길동"처럼 띄어 쓴 이름도 잡도록 공백을 뺀 글에서도 찾는다.
        var compact = Compact(text);
        foreach (var s in roster)
        {
            if (s.Name.Length >= 2 && (text.Contains(s.Name, StringComparison.Ordinal) || Compact(s.Name) is { Length: >= 2 } name && compact.Contains(name, StringComparison.Ordinal)))
                return "문항 이름·판독 규칙에 학생 이름이 들어 있습니다. 과제 설정에서 지운 뒤 다시 시작하세요.";
            if (s.StudentNumber.Length >= 4 && text.Contains(s.StudentNumber, StringComparison.Ordinal))
                return "문항 이름·판독 규칙에 학번이 들어 있습니다. 과제 설정에서 지운 뒤 다시 시작하세요.";
        }
        if (PathRegex().IsMatch(text)) return "문항 이름·판독 규칙에 PC 파일 경로가 들어 있습니다. 과제 설정에서 지운 뒤 다시 시작하세요.";
        return null;
    }

    private static string Compact(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    [GeneratedRegex(@"[A-Za-z]:\\|\\\\[^\\\s]+\\")]
    private static partial Regex PathRegex();
}
