namespace Songeul.Core.Ocr;

/// <summary>
/// 실행 안 쪽 하나의 상태. Pending: 보낼 차례. Sending: 보내는 중(호출 직전에 저장).
/// Waiting: 속도 제한으로 다음 시도 시각을 기다림. Done: 결과 저장. Failed: 이 쪽의 오류.
/// Unknown: 보냈지만 응답을 받지 못함(결과 미확인) — 교사가 고를 때만 다시 보낸다.
/// Moved: 교사가 남은 쪽을 다른 실행으로 옮김(이 실행에서는 더 보내지 않는다).
/// </summary>
public enum OcrPageState { Pending, Sending, Waiting, Done, Failed, Unknown, Moved }

/// <summary>Running: 진행 중이거나 진행할 수 있음. Paused: 한도·인증·앱 종료 등으로 멈춤. Completed: 보낼 쪽이 남지 않음.</summary>
public enum OcrRunStatus { Running, Paused, Completed }

public enum RetryAction { Retry, Pause, FailPage, MarkUnknown }

public sealed record RetryDecision(RetryAction Action, TimeSpan Delay, string Reason);

/// <summary>
/// 실패를 다음 행동으로 바꾼다. 확실한 속도 제한만 쪽당 최대 2회 재시도하고,
/// 60초를 넘는 대기·계속되는 제한·사용량 한도·인증 문제는 실행을 일시정지한다.
/// </summary>
public static class RetryPolicy
{
    public const int MaxRetries = 2;
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(10);

    /// <param name="retriesSoFar">이 쪽에서 이미 한 재시도 횟수.</param>
    public static RetryDecision Decide(OcrFailure failure, int retriesSoFar) => failure.Kind switch
    {
        OcrFailureKind.RateLimited when retriesSoFar >= MaxRetries
            => new(RetryAction.Pause, TimeSpan.Zero, $"속도 제한이 계속됩니다. 잠시 뒤 재개하세요. ({failure.Message})"),
        OcrFailureKind.RateLimited when (failure.RetryAfter ?? DefaultWait) > MaxWait
            => new(RetryAction.Pause, TimeSpan.Zero, $"속도 제한으로 {Math.Ceiling((failure.RetryAfter ?? DefaultWait).TotalSeconds)}초 넘게 기다려야 합니다. 나중에 재개하세요. ({failure.Message})"),
        OcrFailureKind.RateLimited
            => new(RetryAction.Retry, failure.RetryAfter is { } wait && wait > TimeSpan.Zero ? wait : DefaultWait, failure.Message),
        OcrFailureKind.QuotaExceeded
            => new(RetryAction.Pause, TimeSpan.Zero, $"사용량 또는 결제 한도에 걸렸습니다. 한도가 풀린 뒤 재개하거나 다른 엔진으로 새 실행을 시작하세요. ({failure.Message})"),
        OcrFailureKind.Auth
            => new(RetryAction.Pause, TimeSpan.Zero, $"로그인 또는 API 키 문제로 멈췄습니다. 엔진 연결을 확인한 뒤 재개하세요. ({failure.Message})"),
        OcrFailureKind.Network
            => new(RetryAction.Pause, TimeSpan.Zero, $"네트워크에 연결하지 못했습니다. 연결을 확인한 뒤 재개하세요. ({failure.Message})"),
        OcrFailureKind.NoResponse
            => new(RetryAction.MarkUnknown, TimeSpan.Zero, $"보낸 뒤 응답을 받지 못했습니다. 사용량이 이미 들었을 수 있습니다. ({failure.Message})"),
        _ => new(RetryAction.FailPage, TimeSpan.Zero, failure.Message),
    };
}
