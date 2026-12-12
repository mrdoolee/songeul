using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Songeul.Core.Ocr;

namespace Songeul.Infrastructure.Ocr.Engines;

/// <summary>
/// Gemini API(generateContent). 결제 계정이 연결된 Google Cloud 프로젝트의 API 키를 쓴다(제품 개선에 쓰이지 않는 경로).
/// 강도: 2.5 계열은 thinkingBudget, 그 밖은 thinkingLevel.
/// </summary>
public sealed class GeminiEngine(HttpClient http, Func<string?> apiKey, TimeSpan? timeout = null) : IOcrEngine
{
    public const string Endpoint = "https://generativelanguage.googleapis.com/v1beta/models/";

    public EngineKind Kind => EngineKind.Gemini;

    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromMinutes(3);

    public static JsonObject Body(OcrRequest request)
    {
        var schema = JsonNode.Parse(OcrSchema.Json)!;
        StripAdditional(schema);
        var generation = new JsonObject
        {
            ["responseMimeType"] = "application/json",
            ["responseJsonSchema"] = schema,
        };
        if (Thinking(request.Settings) is JsonObject thinking) generation["thinkingConfig"] = thinking;
        return new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(
                    new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = "image/png", ["data"] = Convert.ToBase64String(request.Png) } },
                    new JsonObject { ["text"] = OcrSchema.Instruction(request.Questions, request.IsCrop, request.PageIndex) }),
            }),
            ["generationConfig"] = generation,
        };
    }

    private static JsonObject? Thinking(OcrRunSettings s)
    {
        if (s.Effort is null) return null;
        if (s.Model.StartsWith("gemini-2.5", StringComparison.OrdinalIgnoreCase))
            return new JsonObject { ["thinkingBudget"] = s.Effort switch { "low" => 1024, "medium" => 8192, _ => 24576 } };
        return new JsonObject { ["thinkingLevel"] = s.Effort };
    }

    private static void StripAdditional(JsonNode? node)
    {
        if (node is JsonObject o)
        {
            o.Remove("additionalProperties");
            foreach (var (_, v) in o.ToList()) StripAdditional(v);
        }
        else if (node is JsonArray a)
            foreach (var v in a) StripAdditional(v);
    }

    public async Task<OcrOutcome> RecognizeAsync(OcrRequest request, CancellationToken cancellation)
    {
        var key = apiKey()?.Trim();
        if (string.IsNullOrWhiteSpace(key)) return OcrOutcome.Fail(OcrFailureKind.Auth, "Gemini API 키가 없습니다. 엔진 설정에서 키를 입력하세요.");
        if (request.ExpectedFingerprint is not null && FailureText.Hash(key) != request.ExpectedFingerprint)
            return OcrOutcome.Fail(OcrFailureKind.Auth, "확인한 뒤 Gemini API 키가 바뀌었습니다. 새 키의 데이터 사용 설정을 확인하세요.");
        using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint + Uri.EscapeDataString(request.Settings.Model) + ":generateContent")
        {
            Content = new StringContent(Body(request).ToJsonString(), Encoding.UTF8, "application/json"),
        };
        message.Headers.Add("x-goog-api-key", key);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timer.CancelAfter(_timeout);
        HttpResponseMessage response;
        string body;
        try
        {
            response = await http.SendAsync(message, timer.Token).ConfigureAwait(false);
            body = await response.Content.ReadAsStringAsync(timer.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return OcrOutcome.Fail(OcrFailureKind.NoResponse, "Gemini가 제한 시간 안에 응답하지 않았습니다.");
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError)
        {
            return OcrOutcome.Fail(OcrFailureKind.Network, ex.Message);
        }
        catch (HttpRequestException ex)
        {
            return OcrOutcome.Fail(OcrFailureKind.NoResponse, ex.Message);
        }
        using (response)
            return Parse(response.StatusCode, response.Headers.RetryAfter, body, request.Settings);
    }

    public static OcrOutcome Parse(HttpStatusCode status, RetryConditionHeaderValue? retryHeader, string body, OcrRunSettings settings)
    {
        if (status != HttpStatusCode.OK) return Failure((int)status, retryHeader, body);
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("promptFeedback", out var pf) && pf.TryGetProperty("blockReason", out var br))
                return OcrOutcome.Fail(OcrFailureKind.Other, $"Gemini가 요청을 거절했습니다({br.GetString()}).");
            if (!root.TryGetProperty("candidates", out var cands) || cands.GetArrayLength() == 0)
                return OcrOutcome.Fail(OcrFailureKind.BadOutput, "Gemini 응답에 결과가 없습니다.");
            var cand = cands[0];
            var text = new StringBuilder();
            if (cand.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
                foreach (var p in parts.EnumerateArray())
                    if (!(p.TryGetProperty("thought", out var th) && th.ValueKind == JsonValueKind.True) && p.TryGetProperty("text", out var tx))
                        text.Append(tx.GetString());
            var page = OcrSchema.TryParse(text.ToString());
            if (page is null)
            {
                var reason = cand.TryGetProperty("finishReason", out var fr) ? fr.GetString() : null;
                return OcrOutcome.Fail(OcrFailureKind.BadOutput, $"Gemini 응답을 문항별 결과로 해석하지 못했습니다{(reason is null ? "" : $" ({reason})")}.");
            }
            long? input = null, output = null;
            if (root.TryGetProperty("usageMetadata", out var um))
            {
                if (um.TryGetProperty("promptTokenCount", out var pt)) input = pt.GetInt64();
                if (um.TryGetProperty("candidatesTokenCount", out var ct)) output = ct.GetInt64();
                if (um.TryGetProperty("thoughtsTokenCount", out var tt)) output = (output ?? 0) + tt.GetInt64();
            }
            var model = root.TryGetProperty("modelVersion", out var mv) ? mv.GetString() : settings.Model;
            return OcrOutcome.Success(page, new OcrUsage(model, input, output));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return OcrOutcome.Fail(OcrFailureKind.BadOutput, "Gemini 응답 형식을 읽지 못했습니다.");
        }
    }

    private static OcrOutcome Failure(int status, RetryConditionHeaderValue? retryHeader, string body)
    {
        string message = body;
        TimeSpan? retry = retryHeader?.Delta ?? (retryHeader?.Date is DateTimeOffset when ? when - DateTimeOffset.UtcNow : null);
        if (retry is { } r && r < TimeSpan.Zero) retry = TimeSpan.Zero;
        var perDay = false;
        var perMinute = false;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e))
            {
                message = e.TryGetProperty("message", out var m) ? m.GetString() ?? body : body;
                if (e.TryGetProperty("details", out var details))
                    foreach (var d in details.EnumerateArray())
                    {
                        if (d.TryGetProperty("retryDelay", out var rd) && FailureText.RetryAfter("retrydelay " + rd.GetString()) is TimeSpan t)
                            retry = retry is TimeSpan h && h > t ? h : t;
                        if (d.TryGetProperty("violations", out var vs))
                            foreach (var v in vs.EnumerateArray())
                            {
                                var q = v.TryGetProperty("quotaId", out var qid) ? qid.GetString() ?? "" : "";
                                perDay |= q.Contains("PerDay", StringComparison.OrdinalIgnoreCase);
                                perMinute |= q.Contains("PerMinute", StringComparison.OrdinalIgnoreCase);
                            }
                    }
            }
        }
        catch (JsonException)
        {
        }
        var quotaText = message.Contains("quota", StringComparison.OrdinalIgnoreCase) && !perMinute;
        if (status == 429)
            return perDay || quotaText || message.Contains("billing", StringComparison.OrdinalIgnoreCase) || message.Contains("spending cap", StringComparison.OrdinalIgnoreCase)
                ? OcrOutcome.Fail(OcrFailureKind.QuotaExceeded, message, retry)
                : OcrOutcome.Fail(OcrFailureKind.RateLimited, message, retry);
        // 503(과부하)은 요청을 처리하지 않은 것이므로 잠시 뒤 다시 보낸다. 500·502·504는 처리됐는지 알 수 없어 결과 미확인으로 둔다.
        if (status == 503)
            return OcrOutcome.Fail(OcrFailureKind.RateLimited, $"Gemini 서버가 일시적으로 바쁩니다(503). {message}", retry);
        if (status is 500 or 502 or 504)
            return OcrOutcome.Fail(OcrFailureKind.NoResponse, $"Gemini 서버 오류로 결과를 확인하지 못했습니다({status}). {message}");
        var f = FailureText.Classify(message, status);
        return OcrOutcome.Fail(f.Kind, f.Message, f.RetryAfter ?? retry);
    }

    public Task<AccountCheck> CheckAccountAsync(CancellationToken cancellation)
    {
        var key = apiKey();
        return Task.FromResult(string.IsNullOrWhiteSpace(key)
            ? new AccountCheck(null, "API 키 없음", "Gemini API 키를 입력하세요. 결제 계정이 연결된 Google Cloud 프로젝트의 키여야 입력이 제품 개선에 쓰이지 않습니다.")
            : new AccountCheck(FailureText.Hash(key.Trim()), $"Gemini API 키 …{key.Trim()[^Math.Min(4, key.Trim().Length)..]}", null));
    }
}
