using System.Text.Json;
using Songeul.Core.Ocr;

namespace Songeul.Infrastructure.Ocr.Engines;

/// <summary>
/// 교사가 로그인한 Codex CLI(ChatGPT 구독)를 헤드리스로 부른다. 작업 폴더에는 제거본만 두고,
/// 셸·앱·플러그인·브라우저·웹 검색·사용자 설정을 끈다. 도구를 쓴 흔적이 있으면 결과를 버린다.
/// </summary>
public sealed class CodexCliEngine(IProcessRunner runner, string? executable = null, string? codexHome = null, TimeSpan? timeout = null) : IOcrEngine
{
    public EngineKind Kind => EngineKind.Codex;

    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromMinutes(5);

    private static readonly string[] DisabledFeatures =
        ["shell_tool", "apps", "plugins", "browser_use", "computer_use", "in_app_browser", "image_generation", "hooks", "multi_agent"];

    private static readonly string[] ToolItemTypes = ["command_execution", "web_search", "mcp_tool_call", "file_change", "computer_use", "browser"];

    /// <summary>ChatGPT 로그인 경로만 쓰도록 다른 API 키·엔드포인트 설정을 자식 프로세스에서 지운다.</summary>
    public static readonly IReadOnlyList<string> IsolatedEnvironment =
        ["OPENAI_API_KEY", "OPENAI_BASE_URL", "OPENAI_API_BASE", "OPENAI_ORG_ID", "OPENAI_PROJECT_ID", "CODEX_API_KEY", "AZURE_OPENAI_API_KEY"];

    /// <summary>
    /// 로그인 정보 저장소를 파일(~/.codex/auth.json)로 고정한다. 로그인·로그인 확인·OCR 실행이 모두 같은 곳을 보고, 계정 확인이
    /// 그 파일로 계정을 구별한다(사용자 설정이 키체인이어도 어긋나지 않게).
    /// </summary>
    public const string FileCredentialStore = "cli_auth_credentials_store=file";

    public static string? DefaultExecutable() => CliLocator.Codex(CliPlaces.Current());

    public static string DefaultHome() => Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } h
        ? h
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

    private string? Exe => executable ?? DefaultExecutable();

    private string Home => codexHome ?? DefaultHome();

    public static IReadOnlyList<string> Arguments(OcrRunSettings settings, string imagePath, string schemaPath, string outPath, string workDir, string instruction)
    {
        var args = new List<string> { "exec", "-i", imagePath, "--sandbox", "read-only", "--skip-git-repo-check", "--ephemeral", "--ignore-user-config", "--ignore-rules", "-c", FileCredentialStore };
        foreach (var f in DisabledFeatures) args.AddRange(["--disable", f]);
        args.AddRange(["-c", "web_search=\"disabled\"", "--output-schema", schemaPath, "-o", outPath, "--json", "--color", "never"]);
        if (settings.Model.Length > 0) args.AddRange(["-m", settings.Model]);
        if (settings.Effort is not null) args.AddRange(["-c", $"model_reasoning_effort=\"{settings.Effort}\""]);
        args.AddRange(["-C", workDir, instruction]);
        return args;
    }

    public async Task<OcrOutcome> RecognizeAsync(OcrRequest request, CancellationToken cancellation)
    {
        if (Exe is not string exe) return OcrOutcome.Fail(OcrFailureKind.Auth, "Codex(codex.exe)를 찾을 수 없습니다. Codex 앱을 설치해 로그인하거나, OCR 3단계에서 [설치]를 누른 뒤 [로그인]을 누르세요.");
        using var work = new ScratchFolder();
        using var meta = new ScratchFolder();
        var image = Path.Combine(work.Path, request.Code + ".png");
        var schema = Path.Combine(meta.Path, "schema.json");
        try
        {
            await File.WriteAllBytesAsync(image, request.Png, cancellation).ConfigureAwait(false);
            await File.WriteAllTextAsync(schema, OcrSchema.Json, cancellation).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 아직 아무것도 보내지 않았다.
            return OcrOutcome.Fail(OcrFailureKind.Other, "임시 작업 폴더를 준비하지 못했습니다: " + ex.Message);
        }
        var outPath = Path.Combine(meta.Path, "last.json");
        var args = Arguments(request.Settings, image, schema, outPath, work.Path, OcrSchema.Instruction(request.Questions, request.IsCrop, request.PageIndex));
        var result = await runner.RunAsync(exe, args, "", work.Path, _timeout, cancellation, IsolatedEnvironment).ConfigureAwait(false);
        var last = File.Exists(outPath) ? await File.ReadAllTextAsync(outPath, CancellationToken.None).ConfigureAwait(false) : null;
        return Parse(result, last, request.Settings);
    }

    public static OcrOutcome Parse(ProcessResult result, string? lastMessage, OcrRunSettings settings)
    {
        if (!result.Started) return OcrOutcome.Fail(OcrFailureKind.Network, "Codex를 시작하지 못했습니다: " + result.StdErr);
        long? input = null, output = null;
        string? error = null;
        foreach (var line in result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{')) continue;
            try
            {
                using var d = JsonDocument.Parse(line);
                var root = d.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
                switch (type)
                {
                    case "turn.completed" when root.TryGetProperty("usage", out var u):
                        input = Num(u, "input_tokens");
                        output = Num(u, "output_tokens");
                        break;
                    case "error":
                        error = root.TryGetProperty("message", out var m) ? m.GetString() : root.GetRawText();
                        break;
                    case "turn.failed":
                        error = root.TryGetProperty("error", out var fe) && fe.TryGetProperty("message", out var fm) ? fm.GetString() : root.GetRawText();
                        break;
                    case "item.started" or "item.completed" when root.TryGetProperty("item", out var item)
                                                                  && item.TryGetProperty("type", out var it) && ToolItemTypes.Contains(it.GetString()):
                        return OcrOutcome.Fail(OcrFailureKind.Other, $"Codex가 도구({it.GetString()})를 쓰려 해서 결과를 버렸습니다. Codex 설정을 확인하세요.");
                }
            }
            catch (JsonException)
            {
            }
        }

        var page = OcrSchema.TryParse(lastMessage);
        if (page is not null && result.ExitCode == 0 && error is null)
            return OcrOutcome.Success(page, new OcrUsage(settings.Model.Length > 0 ? settings.Model : null, input, output));

        if (result.TimedOut) return OcrOutcome.Fail(OcrFailureKind.NoResponse, "Codex가 제한 시간 안에 응답하지 않았습니다.");
        var text = error ?? result.StdErr.Trim();
        if (text.Length == 0)
            return page is null && result.ExitCode == 0
                ? OcrOutcome.Fail(OcrFailureKind.BadOutput, "Codex 응답을 문항별 결과로 해석하지 못했습니다.")
                : OcrOutcome.Fail(OcrFailureKind.NoResponse, $"Codex가 결과 없이 끝났습니다(종료 코드 {result.ExitCode}).");
        var f = FailureText.Classify(text);
        return OcrOutcome.Fail(f.Kind == OcrFailureKind.Other && input is null ? OcrFailureKind.NoResponse : f.Kind, f.Message, f.RetryAfter);
    }

    private static long? Num(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;

    public async Task<AccountCheck> CheckAccountAsync(CancellationToken cancellation)
    {
        if (Exe is not string exe) return new AccountCheck(null, "Codex 없음", "Codex(codex.exe)를 찾을 수 없습니다. Codex 앱을 설치해 로그인하거나, 아래 [설치]로 Codex CLI를 설치한 뒤 [로그인]을 누르세요.");
        using var work = new ScratchFolder();
        var r = await runner.RunAsync(exe, ["login", "status", "-c", FileCredentialStore], "", work.Path, TimeSpan.FromSeconds(30), cancellation, IsolatedEnvironment).ConfigureAwait(false);
        var authPath = Path.Combine(Home, "auth.json");
        string? authJson = null;
        try
        {
            if (File.Exists(authPath)) authJson = await File.ReadAllTextAsync(authPath, cancellation).ConfigureAwait(false);
        }
        catch (IOException)
        {
        }
        return ParseAccount(r, authJson);
    }

    public static AccountCheck ParseAccount(ProcessResult status, string? authJson)
    {
        var text = (status.StdOut + "\n" + status.StdErr).Trim();
        if (text.Contains("cli_auth_credentials_store", StringComparison.Ordinal))
            return new AccountCheck(null, "로그인 저장 방식 제한", "이 PC의 Codex 관리 설정이 로그인 정보를 파일에 저장하지 못하게 막고 있어 손글이 계정을 확인할 수 없습니다. 관리자에게 문의하거나 다른 엔진을 쓰세요.");
        if (status.ExitCode != 0 || text.Contains("Not logged in", StringComparison.OrdinalIgnoreCase))
            return new AccountCheck(null, "로그인 안 됨", "Codex에 로그인되어 있지 않습니다. 아래 [로그인]을 누르거나 Codex 앱에서 ChatGPT 계정으로 로그인하세요.");
        string? accountId = null, mode = null, apiKey = null;
        if (authJson is not null)
        {
            try
            {
                using var d = JsonDocument.Parse(authJson);
                if (d.RootElement.TryGetProperty("auth_mode", out var am) && am.ValueKind == JsonValueKind.String) mode = am.GetString();
                if (d.RootElement.TryGetProperty("OPENAI_API_KEY", out var k) && k.ValueKind == JsonValueKind.String) apiKey = k.GetString();
                if (d.RootElement.TryGetProperty("tokens", out var tk) && tk.ValueKind == JsonValueKind.Object
                    && tk.TryGetProperty("account_id", out var a) && a.ValueKind == JsonValueKind.String) accountId = a.GetString();
            }
            catch (JsonException)
            {
            }
        }
        var identity = !string.IsNullOrEmpty(accountId) ? "acct:" + accountId : !string.IsNullOrEmpty(apiKey) ? "key:" + apiKey : null;
        if (identity is null && authJson is null)
            return new AccountCheck(null, "계정 확인 불가", "Codex 로그인 정보가 파일(~/.codex/auth.json)이 아닌 곳(키체인 등)에 저장되어 있어 계정을 구별할 수 없습니다. 아래 [로그인]을 누르면 파일에 저장하도록 다시 로그인합니다.");
        if (identity is null)
            return new AccountCheck(null, "계정 확인 불가", "Codex 로그인 계정을 식별할 수 없습니다. 아래 [로그인]을 눌러 다시 로그인하세요.");
        var chatgpt = accountId is not null && (mode is null or "chatgpt" || text.Contains("ChatGPT", StringComparison.OrdinalIgnoreCase));
        var description = chatgpt ? "ChatGPT 구독 로그인" : "Codex 로그인 (API 키)";
        return new AccountCheck(FailureText.Hash($"{identity}|{mode}"), description, null);
    }

    /// <summary>로컬 Codex 모델 목록(models_cache.json)에서 이미지 입력을 받는 공개 모델을 읽는다. 못 읽으면 기본 목록.</summary>
    public static IReadOnlyList<EngineModel> LoadModels(string? codexHome = null)
    {
        var path = Path.Combine(codexHome ?? DefaultHome(), "models_cache.json");
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(path));
            var models = d.RootElement.ValueKind == JsonValueKind.Array ? d.RootElement
                : d.RootElement.TryGetProperty("models", out var m) ? m : default;
            if (models.ValueKind != JsonValueKind.Array) return EngineCatalog.Defaults(EngineKind.Codex);
            var list = new List<EngineModel>();
            foreach (var model in models.EnumerateArray())
            {
                var slug = model.TryGetProperty("slug", out var s) ? s.GetString() : null;
                var visible = !model.TryGetProperty("visibility", out var v) || v.GetString() == "list";
                var image = !model.TryGetProperty("input_modalities", out var im) || im.EnumerateArray().Any(x => x.GetString() == "image");
                if (slug is null || !visible || !image) continue;
                var efforts = model.TryGetProperty("supported_reasoning_levels", out var lv)
                    ? lv.EnumerateArray().Select(x => x.TryGetProperty("effort", out var e) ? e.GetString() : null).OfType<string>().ToList()
                    : [];
                var def = model.TryGetProperty("default_reasoning_level", out var dl) ? dl.GetString() : null;
                list.Add(new EngineModel(slug, slug, efforts, def is not null && efforts.Contains(def) ? def : efforts.FirstOrDefault()));
            }
            return list.Count > 0 ? list : EngineCatalog.Defaults(EngineKind.Codex);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            return EngineCatalog.Defaults(EngineKind.Codex);
        }
    }
}
