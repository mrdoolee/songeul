using System.Net;
using System.Net.Http;
using System.Text.Json;
using Songeul.Core.Assignments;
using Songeul.Core.Ocr;
using Songeul.Infrastructure.Ocr.Engines;

namespace Songeul.Infrastructure.Tests.Ocr;

/// <summary>프로세스를 실제로 띄우지 않고 인자·입력·작업 폴더를 기록한다.</summary>
public sealed class FakeRunner(Func<string, IReadOnlyList<string>, ProcessResult> respond) : IProcessRunner
{
    public List<(string File, IReadOnlyList<string> Args, string? StdIn, string WorkDir, string[] WorkFiles)> Calls { get; } = [];

    public List<IReadOnlyList<string>?> RemovedEnvironment { get; } = [];

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string? stdin, string workingDirectory, TimeSpan timeout, CancellationToken cancellation, IReadOnlyList<string>? removeEnvironment = null)
    {
        RemovedEnvironment.Add(removeEnvironment);
        Calls.Add((fileName, args, stdin, workingDirectory, Directory.GetFiles(workingDirectory).Select(f => Path.GetFileName(f)).ToArray()));
        // Codex: -o 파일에 마지막 메시지를 쓴 것처럼 흉내 낸다.
        var o = args.ToList().IndexOf("-o");
        var result = respond(workingDirectory, args);
        if (o >= 0 && result.ExitCode == 0 && LastMessage is not null) File.WriteAllText(args[o + 1], LastMessage);
        return Task.FromResult(result);
    }

    public string? LastMessage { get; set; }
}

public class EngineTests
{
    private const string Good = """{"full_text":"1. 산소","items":[{"label":"1","text":"산소","illegible":false}]}""";
    private static readonly OcrRequest Request = new([1, 2, 3], "k7q2", [new QuestionSpec("1", null)], new OcrRunSettings(EngineKind.Claude, "sonnet", "low"), false);

    private static string ClaudeResult(object result) => "{\"type\":\"system\"}\n" + JsonSerializer.Serialize(result) + "\n";

    [Fact]
    public void Claude_arguments_are_isolated_and_not_bare()
    {
        var args = ClaudeCliEngine.Arguments(new OcrRunSettings(EngineKind.Claude, "sonnet", "high"));
        Assert.DoesNotContain("--bare", args);
        foreach (var flag in new[] { "-p", "--restricted", "--strict-mcp-config", "--no-session-persistence" }) Assert.Contains(flag, args);
        Assert.Equal("", args[args.ToList().IndexOf("--tools") + 1]);
        Assert.Equal("high", args[args.ToList().IndexOf("--effort") + 1]);
        Assert.DoesNotContain("--effort", ClaudeCliEngine.Arguments(new OcrRunSettings(EngineKind.Claude, "haiku", null)));
    }

    [Fact]
    public void Claude_stdin_carries_image_and_instruction_only()
    {
        using var doc = JsonDocument.Parse(ClaudeCliEngine.StdIn(Request));
        var content = doc.RootElement.GetProperty("message").GetProperty("content");
        Assert.Equal("AQID", content[0].GetProperty("source").GetProperty("data").GetString());
        Assert.Contains("페이지 전체", content[1].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Claude_runs_in_empty_folder_and_parses_structured_output()
    {
        var runner = new FakeRunner((_, _) => new ProcessResult(0, ClaudeResult(new
        {
            type = "result", is_error = false, structured_output = JsonDocument.Parse(Good).RootElement,
            usage = new { input_tokens = 10, cache_read_input_tokens = 5, output_tokens = 7 },
            modelUsage = new Dictionary<string, object> { ["claude-sonnet-4-9"] = new { } },
        }), "", false));
        var outcome = await new ClaudeCliEngine(runner, "claude.exe").RecognizeAsync(Request, CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal("산소", outcome.Result!.Items[0].Text);
        Assert.Equal(new OcrUsage("claude-sonnet-4-9", 15, 7), outcome.Usage);
        Assert.Empty(runner.Calls[0].WorkFiles);
        Assert.False(Directory.Exists(runner.Calls[0].WorkDir));
    }

    [Theory]
    [InlineData(429, "API Error: 429 rate_limit_error. try again in 12s", OcrFailureKind.RateLimited)]
    [InlineData(null, "Claude AI usage limit reached|1764000000", OcrFailureKind.QuotaExceeded)]
    [InlineData(401, "Invalid API key · Please run /login", OcrFailureKind.Auth)]
    [InlineData(500, "API Error: 500 internal", OcrFailureKind.Other)]
    public void Claude_errors_are_classified(int? status, string text, OcrFailureKind kind)
    {
        var outcome = ClaudeCliEngine.Parse(new ProcessResult(1, ClaudeResult(new { type = "result", is_error = true, api_error_status = status, result = text }), "", false));
        Assert.Equal(kind, outcome.Failure!.Kind);
        if (kind == OcrFailureKind.RateLimited) Assert.Equal(TimeSpan.FromSeconds(12), outcome.Failure.RetryAfter);
    }

    [Fact]
    public void Claude_timeout_or_silent_exit_is_unknown()
    {
        Assert.Equal(OcrFailureKind.NoResponse, ClaudeCliEngine.Parse(new ProcessResult(-1, "", "", TimedOut: true)).Failure!.Kind);
        Assert.Equal(OcrFailureKind.NoResponse, ClaudeCliEngine.Parse(new ProcessResult(3, "", "", false)).Failure!.Kind);
        Assert.Equal(OcrFailureKind.Network, ClaudeCliEngine.Parse(new ProcessResult(-1, "", "not found", false, Started: false)).Failure!.Kind);
    }

    [Fact]
    public void Claude_unparseable_result_is_bad_output()
        => Assert.Equal(OcrFailureKind.BadOutput,
            ClaudeCliEngine.Parse(new ProcessResult(0, ClaudeResult(new { type = "result", is_error = false, result = "그냥 글" }), "", false)).Failure!.Kind);

    [Fact]
    public void Claude_account_fingerprint_changes_with_account()
    {
        var a = ClaudeCliEngine.ParseAccount(new ProcessResult(0, """{"loggedIn":true,"authMethod":"claude.ai","orgId":"o1","email":"t@x","subscriptionType":"pro"}""", "", false));
        var b = ClaudeCliEngine.ParseAccount(new ProcessResult(0, """{"loggedIn":true,"authMethod":"claude.ai","orgId":"o2","email":"u@x"}""", "", false));
        Assert.True(a.Ready);
        Assert.NotEqual(a.Fingerprint, b.Fingerprint);
        Assert.Contains("pro", a.Description);
        Assert.False(ClaudeCliEngine.ParseAccount(new ProcessResult(0, """{"loggedIn":false}""", "", false)).Ready);
    }

    [Fact]
    public async Task Codex_gets_only_redacted_image_in_work_folder_and_tools_disabled()
    {
        var runner = new FakeRunner((_, _) => new ProcessResult(0, """{"type":"turn.completed","usage":{"input_tokens":900,"output_tokens":40}}""", "", false)) { LastMessage = Good };
        var settings = new OcrRunSettings(EngineKind.Codex, "gpt-6.2-sol", "low");
        var outcome = await new CodexCliEngine(runner, "codex.exe").RecognizeAsync(Request with { Settings = settings }, CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal(new OcrUsage("gpt-6.2-sol", 900, 40), outcome.Usage);
        var call = runner.Calls[0];
        Assert.Equal(["k7q2.png"], call.WorkFiles);
        Assert.Equal("", call.StdIn);
        var args = call.Args.ToList();
        foreach (var f in new[] { "shell_tool", "apps", "plugins", "browser_use", "computer_use" }) Assert.Contains(f, args);
        Assert.Contains("--ignore-user-config", args);
        Assert.Equal("-c", args[args.IndexOf(CodexCliEngine.FileCredentialStore) - 1]);   // 로그인과 같은 파일 저장소
        Assert.Contains("--ephemeral", args);
        Assert.Equal("read-only", args[args.IndexOf("--sandbox") + 1]);
        Assert.Equal(call.WorkDir, args[args.IndexOf("-C") + 1]);
        Assert.Contains("model_reasoning_effort=\"low\"", args);
        Assert.DoesNotContain(args[args.IndexOf("--output-schema") + 1], call.WorkFiles);
    }

    [Fact]
    public void Codex_tool_use_discards_result()
    {
        var outcome = CodexCliEngine.Parse(new ProcessResult(0, """{"type":"item.started","item":{"type":"command_execution","command":"dir"}}""", "", false), Good, new OcrRunSettings(EngineKind.Codex, "", null));
        Assert.False(outcome.Succeeded);
        Assert.Contains("도구", outcome.Failure!.Message);
    }

    [Theory]
    [InlineData("""{"type":"error","message":"You've hit your usage limit. Try again in 3 days."}""", OcrFailureKind.QuotaExceeded)]
    [InlineData("""{"type":"turn.failed","error":{"message":"Rate limit reached. Please try again in 20s."}}""", OcrFailureKind.RateLimited)]
    [InlineData("""{"type":"error","message":"stream disconnected before completion"}""", OcrFailureKind.NoResponse)]
    [InlineData("""{"type":"error","message":"401 Unauthorized"}""", OcrFailureKind.Auth)]
    public void Codex_errors_are_classified(string line, OcrFailureKind kind)
        => Assert.Equal(kind, CodexCliEngine.Parse(new ProcessResult(1, line, "", false), null, new OcrRunSettings(EngineKind.Codex, "", null)).Failure!.Kind);

    [Fact]
    public void Codex_account_requires_login()
    {
        Assert.False(CodexCliEngine.ParseAccount(new ProcessResult(1, "Not logged in", "", false), null).Ready);
        var a = CodexCliEngine.ParseAccount(new ProcessResult(0, "Logged in using ChatGPT", "", false), """{"auth_mode":"chatgpt","tokens":{"account_id":"acc-1"}}""");
        var b = CodexCliEngine.ParseAccount(new ProcessResult(0, "Logged in using ChatGPT", "", false), """{"auth_mode":"chatgpt","tokens":{"account_id":"acc-2"}}""");
        Assert.True(a.Ready);
        Assert.Equal("ChatGPT 구독 로그인", a.Description);
        Assert.NotEqual(a.Fingerprint, b.Fingerprint);

        // 로그인은 됐는데 auth.json이 없으면(키체인 저장) [로그인]으로 파일 저장 로그인을 안내한다.
        var keyring = CodexCliEngine.ParseAccount(new ProcessResult(0, "Logged in using ChatGPT", "", false), null);
        Assert.False(keyring.Ready);
        Assert.Contains("[로그인]", keyring.Problem);
        // 관리 설정이 파일 저장을 막으면 그 사실을 알린다.
        var managed = CodexCliEngine.ParseAccount(new ProcessResult(1, "", "Error loading configuration: cli_auth_credentials_store is restricted", false), null);
        Assert.Equal("로그인 저장 방식 제한", managed.Description);
    }

    [Fact]
    public async Task Codex_account_check_reads_the_same_file_credential_store_as_login_and_runs()
    {
        var runner = new FakeRunner((_, _) => new ProcessResult(0, "Logged in using ChatGPT", "", false));
        await new CodexCliEngine(runner, "codex.exe", Path.Combine(Path.GetTempPath(), $"songeul-nohome-{Guid.NewGuid():N}")).CheckAccountAsync(CancellationToken.None);
        Assert.Equal(["login", "status", "-c", CodexCliEngine.FileCredentialStore], runner.Calls[0].Args);
    }

    [Fact]
    public void Codex_models_come_from_local_cache()
    {
        var home = Path.Combine(Path.GetTempPath(), $"songeul-codex-{Guid.NewGuid():N}");
        Directory.CreateDirectory(home);
        try
        {
            File.WriteAllText(Path.Combine(home, "models_cache.json"), """
                {"models":[
                  {"slug":"m-a","visibility":"list","input_modalities":["text","image"],"supported_reasoning_levels":[{"effort":"low"},{"effort":"high"}],"default_reasoning_level":"low"},
                  {"slug":"m-hidden","visibility":"hide","input_modalities":["text","image"]},
                  {"slug":"m-text","visibility":"list","input_modalities":["text"]}
                ]}
                """);
            var models = CodexCliEngine.LoadModels(home);
            var m = Assert.Single(models);
            Assert.Equal(("m-a", "low"), (m.Id, m.DefaultEffort));
            Assert.Equal(["low", "high"], m.Efforts);
            Assert.Equal(EngineCatalog.Defaults(EngineKind.Codex).Select(x => x.Id), CodexCliEngine.LoadModels(Path.Combine(home, "none")).Select(x => x.Id));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    private sealed class FakeHandler(HttpStatusCode status, string body, Exception? throws = null) : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (throws is not null) throw throws;
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    private static OcrRequest GeminiRequest(string model = "gemini-2.5-flash", string? effort = "low")
        => Request with { Settings = new OcrRunSettings(EngineKind.Gemini, model, effort) };

    [Fact]
    public async Task Gemini_sends_key_header_schema_and_thinking()
    {
        var response = JsonSerializer.Serialize(new
        {
            candidates = new[] { new { content = new { parts = new object[] { new { text = "생각", thought = true }, new { text = Good } } } } },
            usageMetadata = new { promptTokenCount = 300, candidatesTokenCount = 20 },
            modelVersion = "gemini-2.5-flash-001",
        });
        var handler = new FakeHandler(HttpStatusCode.OK, response);
        var outcome = await new GeminiEngine(new HttpClient(handler), () => "KEY123").RecognizeAsync(GeminiRequest(), CancellationToken.None);

        Assert.True(outcome.Succeeded);
        Assert.Equal(new OcrUsage("gemini-2.5-flash-001", 300, 20), outcome.Usage);
        Assert.Equal("KEY123", handler.Last!.Headers.GetValues("x-goog-api-key").Single());
        Assert.DoesNotContain("KEY123", handler.Last.RequestUri!.ToString());
        Assert.EndsWith("models/gemini-2.5-flash:generateContent", handler.Last.RequestUri.AbsolutePath);
        using var body = JsonDocument.Parse(handler.LastBody!);
        var gen = body.RootElement.GetProperty("generationConfig");
        Assert.Equal(1024, gen.GetProperty("thinkingConfig").GetProperty("thinkingBudget").GetInt32());
        Assert.DoesNotContain("additionalProperties", gen.GetProperty("responseJsonSchema").GetRawText());
    }

    [Fact]
    public void Gemini_3_uses_thinking_level()
    {
        var gen = GeminiEngine.Body(GeminiRequest("gemini-3-pro-preview", "high"))["generationConfig"]!;
        Assert.Equal("high", gen["thinkingConfig"]!["thinkingLevel"]!.GetValue<string>());
    }

    [Fact]
    public void Gemini_429_per_minute_is_rate_limit_with_delay_per_day_is_quota()
    {
        var perMinute = """{"error":{"code":429,"message":"Resource exhausted","status":"RESOURCE_EXHAUSTED","details":[{"@type":"type.googleapis.com/google.rpc.RetryInfo","retryDelay":"17s"},{"@type":"type.googleapis.com/google.rpc.QuotaFailure","violations":[{"quotaId":"GenerateRequestsPerMinutePerProject"}]}]}}""";
        var o = GeminiEngine.Parse((HttpStatusCode)429, null, perMinute, GeminiRequest().Settings);
        Assert.Equal((OcrFailureKind.RateLimited, TimeSpan.FromSeconds(17)), (o.Failure!.Kind, o.Failure.RetryAfter!.Value));
        var perDay = perMinute.Replace("PerMinute", "PerDay");
        Assert.Equal(OcrFailureKind.QuotaExceeded, GeminiEngine.Parse((HttpStatusCode)429, null, perDay, GeminiRequest().Settings).Failure!.Kind);
        Assert.Equal(OcrFailureKind.Auth, GeminiEngine.Parse(HttpStatusCode.BadRequest, null, """{"error":{"message":"API key not valid. Please pass a valid API key."}}""", GeminiRequest().Settings).Failure!.Kind);
    }

    [Fact]
    public async Task Gemini_connection_failure_before_send_is_network_and_drop_is_unknown()
    {
        var dns = new HttpRequestException(HttpRequestError.NameResolutionError, "no dns");
        var dropped = new HttpRequestException(HttpRequestError.ResponseEnded, "ended");
        Assert.Equal(OcrFailureKind.Network, (await new GeminiEngine(new HttpClient(new FakeHandler(HttpStatusCode.OK, "", dns)), () => "k").RecognizeAsync(GeminiRequest(), CancellationToken.None)).Failure!.Kind);
        Assert.Equal(OcrFailureKind.NoResponse, (await new GeminiEngine(new HttpClient(new FakeHandler(HttpStatusCode.OK, "", dropped)), () => "k").RecognizeAsync(GeminiRequest(), CancellationToken.None)).Failure!.Kind);
    }

    [Fact]
    public async Task Gemini_without_key_is_auth_problem()
    {
        var engine = new GeminiEngine(new HttpClient(new FakeHandler(HttpStatusCode.OK, "")), () => null);
        Assert.Equal(OcrFailureKind.Auth, (await engine.RecognizeAsync(GeminiRequest(), CancellationToken.None)).Failure!.Kind);
        Assert.False((await engine.CheckAccountAsync(CancellationToken.None)).Ready);
    }

    [Theory]
    [InlineData("Please try again in 1m30s", 90)]
    [InlineData("retry after 5 seconds", 5)]
    [InlineData("retrydelay \"750ms\"", 0.75)]
    public void Retry_after_is_parsed(string text, double seconds)
        => Assert.Equal(TimeSpan.FromSeconds(seconds), FailureText.RetryAfter(text.ToLowerInvariant()));

    [Fact]
    public void Account_without_identity_is_not_ready()
    {
        Assert.False(ClaudeCliEngine.ParseAccount(new ProcessResult(0, """{"loggedIn":true,"authMethod":"claude.ai"}""", "", false)).Ready);
        Assert.False(ClaudeCliEngine.ParseAccount(new ProcessResult(0, """{"loggedIn":true,"authMethod":"claude.ai","orgId":"o1"}""", "", false)).Ready);
        Assert.False(ClaudeCliEngine.ParseAccount(new ProcessResult(0, """{"loggedIn":true,"authMethod":"claude.ai","email":"t@x","apiProvider":"bedrock"}""", "", false)).Ready);
        Assert.False(ClaudeCliEngine.ParseAccount(new ProcessResult(0, """{"loggedIn":true,"authMethod":"apiKey","email":"t@x","apiProvider":"firstParty"}""", "", false)).Ready);
        Assert.False(CodexCliEngine.ParseAccount(new ProcessResult(0, "Logged in using ChatGPT", "", false), null).Ready);
        Assert.True(CodexCliEngine.ParseAccount(new ProcessResult(0, "Logged in using an API key", "", false), """{"auth_mode":"apikey","OPENAI_API_KEY":"sk-1"}""").Ready);
    }

    [Fact]
    public async Task Cli_engines_strip_gateway_environment()
    {
        var runner = new FakeRunner((_, _) => new ProcessResult(0, "", "", false));
        await new ClaudeCliEngine(runner, "claude.exe").RecognizeAsync(Request, CancellationToken.None);
        await new CodexCliEngine(runner, "codex.exe").RecognizeAsync(Request with { Settings = new OcrRunSettings(EngineKind.Codex, "m", null) }, CancellationToken.None);
        Assert.Contains("ANTHROPIC_BASE_URL", runner.RemovedEnvironment[0]!);
        Assert.Contains("OPENAI_BASE_URL", runner.RemovedEnvironment[1]!);
    }

    [Fact]
    public async Task Gemini_refuses_key_changed_after_check()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, "{}");
        var engine = new GeminiEngine(new HttpClient(handler), () => "KEY-B");
        var outcome = await engine.RecognizeAsync(GeminiRequest() with { ExpectedFingerprint = FailureText.Hash("KEY-A") }, CancellationToken.None);
        Assert.Equal(OcrFailureKind.Auth, outcome.Failure!.Kind);
        Assert.Null(handler.Last);
    }

    [Theory]
    [InlineData(503, OcrFailureKind.RateLimited)]
    [InlineData(504, OcrFailureKind.NoResponse)]
    [InlineData(500, OcrFailureKind.NoResponse)]
    public void Gemini_server_errors(int status, OcrFailureKind kind)
        => Assert.Equal(kind, GeminiEngine.Parse((HttpStatusCode)status, null, "{}", GeminiRequest().Settings).Failure!.Kind);

    [Fact]
    public void Gemini_longer_delay_wins_and_plain_quota_pauses()
    {
        var header = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(90));
        var body = """{"error":{"message":"Resource exhausted","details":[{"retryDelay":"10s"},{"violations":[{"quotaId":"GenerateRequestsPerMinutePerProject"}]}]}}""";
        Assert.Equal(TimeSpan.FromSeconds(90), GeminiEngine.Parse((HttpStatusCode)429, header, body, GeminiRequest().Settings).Failure!.RetryAfter);
        Assert.Equal(OcrFailureKind.QuotaExceeded,
            GeminiEngine.Parse((HttpStatusCode)429, null, """{"error":{"message":"Quota exceeded for this project."}}""", GeminiRequest().Settings).Failure!.Kind);
    }

    [Fact]
    public void Gemini_retry_after_date_is_used()
    {
        var header = new System.Net.Http.Headers.RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddSeconds(90));
        var o = GeminiEngine.Parse((HttpStatusCode)429, header, """{"error":{"message":"Resource exhausted"}}""", GeminiRequest().Settings);
        Assert.True(o.Failure!.RetryAfter > TimeSpan.FromSeconds(80));
    }
}
