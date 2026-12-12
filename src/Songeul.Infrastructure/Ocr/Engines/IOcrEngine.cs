using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Songeul.Core.Assignments;
using Songeul.Core.Ocr;

namespace Songeul.Infrastructure.Ocr.Engines;

/// <summary>
/// 엔진에 보내는 것: 제거본 PNG(또는 그 일부), 임시 코드, 문항 목록, 실행 설정. 학생 정보는 없다.
/// ExpectedFingerprint는 보내기 직전 확인한 계정 지문 — 엔진이 보낼 때 계정이 다르면 보내지 않는다.
/// PageIndex는 제출 건 안 쪽 번호(0부터) — 다른 쪽에 자리를 정한 문항은 지시문에서 뺀다.
/// </summary>
public sealed record OcrRequest(byte[] Png, string Code, IReadOnlyList<QuestionSpec> Questions, OcrRunSettings Settings, bool IsCrop, string? ExpectedFingerprint = null, int? PageIndex = null);

/// <summary>
/// 엔진 계정 상태. Fingerprint는 계정·API 프로젝트가 바뀌었는지 알기 위한 해시(값 자체는 보이지 않는다).
/// Problem이 있으면 실행할 수 없다.
/// </summary>
public sealed record AccountCheck(string? Fingerprint, string Description, string? Problem)
{
    public bool Ready => Problem is null && Fingerprint is not null;
}

public interface IOcrEngine
{
    EngineKind Kind { get; }

    Task<OcrOutcome> RecognizeAsync(OcrRequest request, CancellationToken cancellation);

    Task<AccountCheck> CheckAccountAsync(CancellationToken cancellation);
}

/// <summary>오류 문구·상태 코드로 실패 종류를 정한다(세 엔진 공통).</summary>
public static partial class FailureText
{
    public static OcrFailure Classify(string? text, int? status = null)
    {
        var t = (text ?? "").Trim();
        var lower = t.ToLowerInvariant();
        var message = t.Length > 400 ? t[..400] + "…" : t.Length == 0 ? "알 수 없는 오류" : t;
        var retry = RetryAfter(lower);

        if (status is 401 or 403 || ContainsAny(lower, "unauthorized", "authentication", "not logged in", "please log in", "please run /login",
                "invalid api key", "api key not valid", "api_key_invalid", "permission_denied", "permission denied", "login required", "expired token", "token expired"))
            return new OcrFailure(OcrFailureKind.Auth, message);
        if (status == 402 || ContainsAny(lower, "usage limit", "quota exceeded", "exceeded your current quota", "billing", "credit balance",
                "insufficient", "out of credits", "payment required", "plan limit", "weekly limit", "monthly limit", "perday"))
            return new OcrFailure(OcrFailureKind.QuotaExceeded, message, retry);
        if (status is 429 or 529 || ContainsAny(lower, "rate limit", "rate_limit", "ratelimit", "too many requests", "overloaded", "resource_exhausted", "resource has been exhausted", "try again in"))
            return new OcrFailure(OcrFailureKind.RateLimited, message, retry);
        if (ContainsAny(lower, "could not resolve", "name resolution", "getaddrinfo", "enotfound", "econnrefused", "network is unreachable", "no internet", "offline"))
            return new OcrFailure(OcrFailureKind.Network, message);
        if (ContainsAny(lower, "stream disconnected", "connection reset", "econnreset", "socket hang up", "timed out", "timeout"))
            return new OcrFailure(OcrFailureKind.NoResponse, message);
        return new OcrFailure(OcrFailureKind.Other, message);
    }

    private static bool ContainsAny(string text, params string[] needles) => needles.Any(n => text.Contains(n, StringComparison.Ordinal));

    /// <summary>"try again in 20s", "retry after 20 seconds", "retryDelay": "20s", "in 1m30s" 같은 대기 시간.</summary>
    public static TimeSpan? RetryAfter(string lower)
    {
        var m = RetryRegex().Match(lower);
        if (!m.Success) return null;
        double total = 0;
        if (m.Groups["m"].Success) total += double.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) * 60;
        if (m.Groups["s"].Success) total += double.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
        if (m.Groups["ms"].Success) total += double.Parse(m.Groups["ms"].Value, CultureInfo.InvariantCulture) / 1000;
        return total > 0 ? TimeSpan.FromSeconds(total) : null;
    }

    [GeneratedRegex("""(?:try again in|retry after|retrydelay"?\s*:?\s*"?|retry in)\s*(?:(?<m>\d+(?:\.\d+)?)\s*m(?:in(?:ute)?s?)?(?!s)\s*)?(?:(?<s>\d+(?:\.\d+)?)\s*s(?:ec(?:ond)?s?)?|(?<ms>\d+)\s*ms)?""")]
    private static partial Regex RetryRegex();

    public static string Hash(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..16];
}
