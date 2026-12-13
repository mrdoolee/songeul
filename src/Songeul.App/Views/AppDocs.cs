using System.IO;
using System.Reflection;

namespace Songeul.App.Views;

/// <summary>앱 안에서 보여 주는 문서: 사용 설명서(docs/guide/사용 안내.md), 개인정보 처리방침, 오픈소스 고지, 제작자 안내, 버전.</summary>
public static class AppDocs
{
    /// <summary>유튜브에 올린 사용법 영상(1~8단계). 사이드바 [영상으로 보기]와 사용 안내 맨 위에서 연다.</summary>
    public const string ManualVideoUrl = "https://youtu.be/dJodgFRHIAA";

    /// <summary>사용 설명서. 설치본에 함께 넣는 `사용 안내.md`와 같은 글을 앱에 묻어 둔다(한 곳만 고치면 된다).</summary>
    public static string Guide => Read("Songeul.Guide.md");

    /// <summary>개인정보 처리방침(docs/privacy-policy.md). 설치본에도 같은 글을 넣는다.</summary>
    public static string Privacy => Read("Songeul.Privacy.md");

    /// <summary>제3자 구성 요소 고지(THIRD_PARTY_NOTICES.md).</summary>
    public static string Notices => Read("Songeul.Notices.md");

    /// <summary>푸터 ‘두리쌤’을 누르면 여는 제작자 안내. 표시만 하는 창이라 앱 자료에는 손대지 않는다.</summary>
    public const string Credit = """
        ## ✨ 제작: 두리쌤

        ## 📌 안내
        - 이 앱은 학습지 스캔 정리와 답안 옮겨 적기를 돕는 보조 도구이며, 아무런 보증 없이 "있는 그대로" 제공됩니다.
        - 학생 연결과 OCR 결과, 정리한 파일은 선생님이 최종 확인합니다.
        - 앱에 쓰인 오픈소스 구성 요소와 라이선스는 화면 아래 [오픈소스 고지]에서 볼 수 있습니다.

        ## 📷 문의
        - Instagram: [trdoolee](https://www.instagram.com/trdoolee)
        - Blog: [blog.naver.com/trdoolee](https://blog.naver.com/trdoolee)

        간단한 질문 위주로 답변드리며, 답변이 늦어질 수 있습니다.
        """;

    /// <summary>사이드바 아래에 보이는 버전(예: v0.1.0).</summary>
    public static string VersionText { get; } = "v" + Version();

    private static string Version()
    {
        var assembly = typeof(AppDocs).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return informational?.Split('+')[0] ?? assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    private static string Read(string name)
    {
        using var stream = typeof(AppDocs).Assembly.GetManifestResourceStream(name)
                           ?? throw new InvalidOperationException($"앱에 묻어 둔 문서를 찾지 못했습니다: {name}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
