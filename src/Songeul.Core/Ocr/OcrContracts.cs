namespace Songeul.Core.Ocr;

/// <summary>외부 답안 OCR 엔진.</summary>
public enum EngineKind { Gemini, Claude, Codex }

/// <summary>한 실행에 고정되는 엔진·모델·추론 강도. Effort가 null이면 모델 기본값.</summary>
public sealed record OcrRunSettings(EngineKind Engine, string Model, string? Effort);

/// <summary>읽기 순서의 문항 하나. Label은 문항 번호·제목, Illegible은 판독 불가 표시. SourceLabel은 앱이 표시 이름을 만들었을 때 엔진이 적은 이름(같은 이름을 또 적어 " (2)"를 붙임, 이름이 없으면 빈 문자열).</summary>
public sealed record OcrItem(string Label, string Text, bool Illegible, string? SourceLabel = null)
{
    /// <summary>엔진이 적은 이름. 교사가 정한 문항인지는 이 이름으로 가린다.</summary>
    public string Source => SourceLabel ?? Label;
}

/// <summary>페이지(또는 박스) 전체 전사와 문항별 추출값.</summary>
public sealed record OcrPageResult(string FullText, IReadOnlyList<OcrItem> Items);

/// <summary>엔진이 알려 준 실제 모델과 사용량(모르면 null).</summary>
public sealed record OcrUsage(string? ActualModel, long? InputTokens, long? OutputTokens);

/// <summary>
/// RateLimited: 잠깐의 속도 제한. QuotaExceeded: 사용량·결제 한도. Auth: 로그인·키 문제.
/// NoResponse: 보낸 뒤 응답을 받지 못함(결과 미확인). Network: 보내기 전에 연결하지 못함.
/// BadOutput: 응답을 해석하지 못함. Other: 그 밖의 오류.
/// </summary>
public enum OcrFailureKind { RateLimited, QuotaExceeded, Auth, NoResponse, Network, BadOutput, Other }

public sealed record OcrFailure(OcrFailureKind Kind, string Message, TimeSpan? RetryAfter = null);

/// <summary>엔진 호출 결과: 성공(Result) 또는 실패(Failure) 중 하나.</summary>
public sealed record OcrOutcome
{
    public OcrPageResult? Result { get; }
    public OcrUsage? Usage { get; }
    public OcrFailure? Failure { get; }

    private OcrOutcome(OcrPageResult? result, OcrUsage? usage, OcrFailure? failure)
    {
        Result = result;
        Usage = usage;
        Failure = failure;
    }

    public static OcrOutcome Success(OcrPageResult result, OcrUsage usage) => new(result, usage, null);

    public static OcrOutcome Fail(OcrFailureKind kind, string message, TimeSpan? retryAfter = null)
        => new(null, null, new OcrFailure(kind, message, retryAfter));

    public bool Succeeded => Result is not null;
}
