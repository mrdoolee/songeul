using Songeul.Core.Assignments;
using Songeul.Core.Ocr;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Tests.Recognition;
using Xunit.Abstractions;

namespace Songeul.Infrastructure.Tests.Ocr;

/// <summary>
/// 실제 구독 CLI를 부르는 확인. SONGEUL_LIVE=1일 때만 실행한다(합성 학습지만 사용). 평소에는 아무것도 하지 않는다.
/// </summary>
public sealed class LiveEngineTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-live-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static bool Live => Environment.GetEnvironmentVariable("SONGEUL_LIVE") == "1";

    private byte[] RedactedPage()
    {
        var page = Path.Combine(_dir, "page.png");
        SyntheticText.Page(page,
        [
            (0.6, 0.04, 0.3, 0.05, "이름: 가상학생", true),
            (0.08, 0.2, 0.84, 0.04, "1. 물을 이루는 원소 두 가지를 쓰시오.", false),
            (0.1, 0.25, 0.6, 0.05, "수소, 산소", false),
            (0.08, 0.35, 0.84, 0.04, "2. 원소 기호 Na의 이름은?", false),
            (0.1, 0.4, 0.6, 0.05, "나트륨", false),
        ], font: "Malgun Gothic");
        var red = Path.Combine(_dir, "code1.png");
        Redactor.Redact(page, [new NormalizedRect(0.6, 0.04, 0.3, 0.05)], red);
        return File.ReadAllBytes(red);
    }

    [Theory]
    [InlineData(EngineKind.Claude, "haiku", null)]
    [InlineData(EngineKind.Codex, "", "low")]
    public async Task Subscription_cli_reads_synthetic_page(EngineKind kind, string model, string? effort)
    {
        if (!Live) return;
        Directory.CreateDirectory(_dir);
        // SONGEUL_LIVE_CODEX_EXE: 특정 codex.exe(예: Codex 데스크톱 앱 사본)로 확인할 때.
        var codexExe = Environment.GetEnvironmentVariable("SONGEUL_LIVE_CODEX_EXE") is { Length: > 0 } x ? x : null;
        IOcrEngine engine = kind == EngineKind.Claude ? new ClaudeCliEngine(new ProcessRunner()) : new CodexCliEngine(new ProcessRunner(), codexExe);
        output.WriteLine($"{kind} executable: {(kind == EngineKind.Claude ? ClaudeCliEngine.DefaultExecutable() : codexExe ?? CodexCliEngine.DefaultExecutable())}");
        var account = await engine.CheckAccountAsync(CancellationToken.None);
        output.WriteLine($"{kind} account: {account.Description} ready={account.Ready} problem={account.Problem}");
        Assert.True(account.Ready);

        if (kind == EngineKind.Codex && model.Length == 0) model = CodexCliEngine.LoadModels()[0].Id;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var outcome = await engine.RecognizeAsync(new OcrRequest(RedactedPage(), "code1", [new QuestionSpec("2", null)],
            new OcrRunSettings(kind, model, effort), false), CancellationToken.None);
        output.WriteLine($"{kind} {watch.Elapsed.TotalSeconds:0.0}s failure={outcome.Failure} usage={outcome.Usage}");
        Assert.True(outcome.Succeeded, outcome.Failure?.Message);
        output.WriteLine(string.Join(" | ", outcome.Result!.Items.Select(i => $"{i.Label}: {i.Text}")));
        Assert.Contains(outcome.Result.Items, i => i.Text.Contains("나트륨", StringComparison.Ordinal));
        Assert.Equal(["2"], outcome.Result.Items.Select(i => i.Label));   // 정하지 않은 1번은 뽑지 않는다
        Assert.Contains("수소", outcome.Result.FullText, StringComparison.Ordinal);
        Assert.DoesNotContain("가상학생", outcome.Result.FullText, StringComparison.Ordinal);
    }
}
