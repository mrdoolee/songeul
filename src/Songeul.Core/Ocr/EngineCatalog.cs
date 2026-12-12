namespace Songeul.Core.Ocr;

/// <summary>모델 하나와 그 모델이 받는 추론 강도. DefaultEffort가 null이면 엔진이 정한다.</summary>
public sealed record EngineModel(string Id, string Label, IReadOnlyList<string> Efforts, string? DefaultEffort);

/// <summary>엔진별로 고를 수 있는 모델과 기본값. Codex는 로컬 모델 목록을 읽을 수 있으면 그걸 쓴다.</summary>
public static class EngineCatalog
{
    public static string Label(EngineKind kind) => kind switch
    {
        EngineKind.Gemini => "Gemini API",
        EngineKind.Claude => "Claude 헤드리스 (Claude 구독)",
        EngineKind.Codex => "GPT 헤드리스 (Codex · ChatGPT 구독)",
        _ => kind.ToString(),
    };

    private static readonly string[] ClaudeEfforts = ["low", "medium", "high", "xhigh", "max"];
    private static readonly string[] GeminiLevels = ["low", "high"];
    private static readonly string[] GeminiBudgets = ["low", "medium", "high"];

    public static IReadOnlyList<EngineModel> Defaults(EngineKind kind) => kind switch
    {
        EngineKind.Claude =>
        [
            new("sonnet", "Sonnet (권장)", ClaudeEfforts, "medium"),
            new("haiku", "Haiku (빠름)", [], null),
            new("opus", "Opus (정밀)", ClaudeEfforts, "medium"),
        ],
        EngineKind.Codex =>
        [
            new("", "계정 기본 모델", ["low", "medium", "high"], "low"),
        ],
        EngineKind.Gemini =>
        [
            new("gemini-2.5-flash", "Gemini 2.5 Flash", GeminiBudgets, "low"),
            new("gemini-2.5-pro", "Gemini 2.5 Pro", GeminiBudgets, "low"),
            new("gemini-3-pro-preview", "Gemini 3 Pro (미리보기)", GeminiLevels, "low"),
        ],
        _ => [],
    };

    /// <summary>강도 값이 모델이 받는 값인지. null(모델 기본값)은 항상 허용.</summary>
    public static bool Accepts(EngineModel model, string? effort) => effort is null || model.Efforts.Contains(effort);
}
