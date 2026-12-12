using System.Text.Json;
using System.Text.Json.Nodes;
using Songeul.Core.Ocr;

namespace Songeul.Infrastructure.Ocr.Engines;

/// <summary>
/// 교사가 로그인한 Claude Code CLI(구독)를 헤드리스로 부른다. 도구·MCP·세션 저장 없이 빈 임시 폴더에서 실행하고,
/// 이미지는 stdin(stream-json)으로 직접 넘긴다. --bare는 구독 인증을 읽지 않으므로 쓰지 않는다.
/// </summary>
public sealed class ClaudeCliEngine(IProcessRunner runner, string? executable = null, TimeSpan? timeout = null) : IOcrEngine
{
    public EngineKind Kind => EngineKind.Claude;

    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromMinutes(4);

    public static string? DefaultExecutable() => CliLocator.Claude(CliPlaces.Current());

    private string? Exe => executable ?? DefaultExecutable();

    /// <summary>
    /// 구독 로그인 경로만 쓰도록 다른 API 키·게이트웨이·클라우드 공급자 설정을 자식 프로세스에서 지운다.
    /// </summary>
    public static readonly IReadOnlyList<string> IsolatedEnvironment =
    [
        "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "ANTHROPIC_BEDROCK_BASE_URL", "ANTHROPIC_VERTEX_BASE_URL",
        "ANTHROPIC_CUSTOM_HEADERS", "ANTHROPIC_MODEL", "ANTHROPIC_SMALL_FAST_MODEL", "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX",
        "CLAUDE_CODE_USE_FOUNDRY", "CLAUDE_CODE_OAUTH_TOKEN", "CLAUDE_CODE_OAUTH_REFRESH_TOKEN", "CLAUDE_CODE_OAUTH_SCOPES",
        "CLAUDE_CONFIG_DIR_OVERRIDE", "CLAUDE_CODE_API_KEY_HELPER",
    ];

    public static IReadOnlyList<string> Arguments(OcrRunSettings settings)
    {
        var args = new List<string>
        {
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--restricted", "--tools", "", "--strict-mcp-config", "--no-session-persistence",
            "--model", settings.Model,
        };
        if (settings.Effort is not null) args.AddRange(["--effort", settings.Effort]);
        args.AddRange(["--json-schema", JsonNode.Parse(OcrSchema.Json)!.ToJsonString()]);
        return args;
    }

    public static string StdIn(OcrRequest request)
    {
        var message = new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject
            {
                ["role"] = "user",
                ["content"] = new JsonArray(
                    new JsonObject
                    {
                        ["type"] = "image",
                        ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/png", ["data"] = Convert.ToBase64String(request.Png) },
                    },
                    new JsonObject { ["type"] = "text", ["text"] = OcrSchema.Instruction(request.Questions, request.IsCrop, request.PageIndex) }),
            },
        };
        return message.ToJsonString() + "\n";
    }

    public async Task<OcrOutcome> RecognizeAsync(OcrRequest request, CancellationToken cancellation)
    {
        if (Exe is not string exe) return OcrOutcome.Fail(OcrFailureKind.Auth, "Claude Code(claude.exe)를 찾을 수 없습니다. OCR 3단계에서 [설치]를 눌러 설치한 뒤 [로그인]을 누르세요.");
        using var work = new ScratchFolder();
        var result = await runner.RunAsync(exe, Arguments(request.Settings), StdIn(request), work.Path, _timeout, cancellation, IsolatedEnvironment).ConfigureAwait(false);
        return Parse(result);
    }

    public static OcrOutcome Parse(ProcessResult result)
    {
        if (!result.Started) return OcrOutcome.Fail(OcrFailureKind.Network, "Claude Code를 시작하지 못했습니다: " + result.StdErr);
        JsonElement? final = null;
        JsonDocument? doc = null;
        foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) continue;
            try
            {
                var d = JsonDocument.Parse(line);
                if (d.RootElement.TryGetProperty("type", out var t) && t.GetString() == "result")
                {
                    doc?.Dispose();
                    doc = d;
                    final = d.RootElement;
                }
                else d.Dispose();
            }
            catch (JsonException)
            {
            }
        }
        using (doc)
        {
            if (final is not JsonElement r)
            {
                if (result.TimedOut) return OcrOutcome.Fail(OcrFailureKind.NoResponse, "Claude Code가 제한 시간 안에 응답하지 않았습니다.");
                var err = result.StdErr.Trim();
                if (err.Length == 0)
                    return OcrOutcome.Fail(OcrFailureKind.NoResponse, $"Claude Code가 결과 없이 끝났습니다(종료 코드 {result.ExitCode}).");
                // 결과 줄 없이 끝난 그 밖의 오류는 요청이 전달됐는지 알 수 없으므로 결과 미확인으로 둔다.
                var f = FailureText.Classify(err);
                return OcrOutcome.Fail(f.Kind == OcrFailureKind.Other ? OcrFailureKind.NoResponse : f.Kind, f.Message, f.RetryAfter);
            }

            var isError = r.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True;
            int? status = r.TryGetProperty("api_error_status", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null;
            var text = r.TryGetProperty("result", out var res) && res.ValueKind == JsonValueKind.String ? res.GetString() : null;
            if (isError)
            {
                var f = FailureText.Classify(text ?? r.GetRawText(), status);
                return OcrOutcome.Fail(f.Kind, f.Message, f.RetryAfter);
            }

            OcrPageResult? page = null;
            if (r.TryGetProperty("structured_output", out var so) && so.ValueKind == JsonValueKind.Object) page = OcrSchema.FromElement(so);
            page ??= OcrSchema.TryParse(text);
            if (page is null) return OcrOutcome.Fail(OcrFailureKind.BadOutput, "Claude 응답을 문항별 결과로 해석하지 못했습니다.");

            string? model = null;
            if (r.TryGetProperty("modelUsage", out var mu) && mu.ValueKind == JsonValueKind.Object)
                model = string.Join(", ", mu.EnumerateObject().Select(p => p.Name));
            long? input = null, output = null;
            if (r.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
            {
                input = Sum(u, "input_tokens", "cache_creation_input_tokens", "cache_read_input_tokens");
                output = Sum(u, "output_tokens");
            }
            return OcrOutcome.Success(page, new OcrUsage(string.IsNullOrEmpty(model) ? null : model, input, output));
        }
    }

    private static long? Sum(JsonElement obj, params string[] names)
    {
        long? total = null;
        foreach (var n in names)
            if (obj.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number) total = (total ?? 0) + v.GetInt64();
        return total;
    }

    public async Task<AccountCheck> CheckAccountAsync(CancellationToken cancellation)
    {
        if (Exe is not string exe) return new AccountCheck(null, "Claude Code 없음", "Claude Code(claude.exe)를 찾을 수 없습니다. 아래 [설치]를 눌러 공식 설치 명령으로 설치한 뒤 [로그인]을 누르세요. Claude 데스크톱 앱만으로는 쓸 수 없습니다.");
        using var work = new ScratchFolder();
        var r = await runner.RunAsync(exe, ["auth", "status", "--json"], null, work.Path, TimeSpan.FromSeconds(30), cancellation, IsolatedEnvironment).ConfigureAwait(false);
        return ParseAccount(r);
    }

    public static AccountCheck ParseAccount(ProcessResult r)
    {
        try
        {
            using var doc = JsonDocument.Parse(r.StdOut);
            var root = doc.RootElement;
            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var loggedIn = root.TryGetProperty("loggedIn", out var li) && li.ValueKind == JsonValueKind.True;
            if (!loggedIn) return new AccountCheck(null, "로그인 안 됨", "Claude Code에 로그인되어 있지 않습니다. 아래 [로그인]을 눌러 구독 계정으로 로그인하세요.");
            var method = Str("authMethod");
            var plan = Str("subscriptionType") ?? Str("planTier");
            if (string.IsNullOrEmpty(Str("email")))
                return new AccountCheck(null, "계정 확인 불가", "Claude Code 로그인 계정(이메일)을 식별할 수 없습니다. claude auth status에 계정이 표시되도록 다시 로그인하세요.");
            // 구독 로그인으로 Anthropic에 직접 보내는 경로만 쓴다(조직 게이트웨이·클라우드 공급자 경유 제외).
            if (Str("apiProvider") is string provider && provider != "firstParty")
                return new AccountCheck(null, "다른 경로", $"Claude Code가 Anthropic 직접 경로가 아닌 {provider}로 설정되어 있습니다. 이 PC에서는 Claude 엔진을 쓸 수 없습니다.");
            if (method is not null && method != "claude.ai")
                return new AccountCheck(null, "구독 로그인 아님", "Claude Code가 구독(claude.ai) 로그인이 아닙니다. 아래 [로그인]을 눌러 구독 계정으로 다시 로그인하세요.");
            var id = $"{Str("orgId")}|{Str("email")}|{method}";
            var description = method == "claude.ai" ? $"Claude 구독 로그인{(plan is null ? "" : $" ({plan})")}" : $"Claude Code 로그인 ({method})";
            return new AccountCheck(FailureText.Hash(id), description, null);
        }
        catch (JsonException)
        {
            return new AccountCheck(null, "확인 실패", "Claude Code 로그인 상태를 읽지 못했습니다. " + r.StdErr.Trim());
        }
    }
}
