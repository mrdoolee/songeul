using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Songeul.Infrastructure.Lookup;

/// <summary>
/// 교사가 새 Apps Script 프로젝트에 붙여 넣을 학생 조회 코드. gas/Logic.js 뒤에 gas/Main.js를 붙이고
/// Main.js의 자리표시에 교사 토큰을 채운다(Node 시험 gas/test/bundle.test.js와 같은 방식).
/// </summary>
public static partial class GasScript
{
    /// <summary>gas/Logic.js의 LOGIC_VERSION. 웹 앱이 이보다 낮은 버전을 알리면 코드를 새로 붙여 넣어야 한다.</summary>
    public const int Version = 3;

    public const string Placeholder = "__SONGEUL_TEACHER_TOKEN__";

    /// <summary>새 Apps Script 프로젝트를 여는 주소.</summary>
    public const string EditorUrl = "https://script.new";

    public static string Build(string token)
    {
        if (!TokenPattern().IsMatch(token)) throw new ArgumentException("교사 토큰 형식이 아닙니다.", nameof(token));
        var main = Read("Songeul.Gas.Main.js");
        if (!main.Contains(Placeholder, StringComparison.Ordinal)) throw new InvalidOperationException("Main.js에 교사 토큰 자리가 없습니다.");
        return Read("Songeul.Gas.Logic.js").TrimEnd() + "\n\n" + main.Replace(Placeholder, token, StringComparison.Ordinal);
    }

    public static bool IsToken(string token) => TokenPattern().IsMatch(token);

    /// <summary>교사 토큰: 256비트 무작위, URL·JS 문자열에 그대로 쓰는 문자만.</summary>
    public static string NewToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Read(string name)
    {
        using var stream = typeof(GasScript).Assembly.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"포함된 리소스 {name}이 없습니다.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{32,64}$")]
    private static partial Regex TokenPattern();
}
