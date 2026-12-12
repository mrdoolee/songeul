using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Ocr;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Ocr;
using Songeul.Infrastructure.Tests.Recognition;

namespace Songeul.App.Tests;

public sealed class OcrViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-ocrvm-{Guid.NewGuid():N}");
    private readonly Database _db;
    private readonly OcrRepository _ocr;
    private readonly Assignment _a;
    private readonly FakeEngine _claude = new(EngineKind.Claude);
    private readonly FakeEngine _codex = new(EngineKind.Codex);
    private readonly DataUseGate _gate = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeTerminal _terminal = new();
    private readonly Dictionary<EngineKind, string?> _cli = new() { [EngineKind.Claude] = null, [EngineKind.Codex] = null };

    public OcrViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new Database(Path.Combine(_dir, "app.db"));
        _db.Migrate();
        var term = new Term(2026, 1);
        new RosterRepository(_db).AddTerm(term);
        _a = new Assignment(Guid.NewGuid(), term, "OCR 과제", new DateOnly(2026, 5, 1), ["2-2"],
            new AssignmentSettings(1, null, [new Region(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.04, 0.3, 0.05))]));
        var assignments = new AssignmentRepository(_db);
        assignments.Create(_a, []);
        var sources = Enumerable.Range(1, 3).Select(i =>
        {
            var p = Path.Combine(_dir, "scan", $"s{i}.jpg");
            SyntheticText.Page(p, [(0.6, 0.04, 0.3, 0.05, "가상학생" + i, true), (0.1, 0.3, 0.5, 0.05, "답 " + i, false)]);
            return p;
        }).ToList();
        new ScanImporter(assignments).Import(_a, AssignmentFolders.For(Work, _a), sources);
        _ocr = new OcrRepository(_db);
    }

    private string Work => Path.Combine(_dir, "work");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private OcrViewModel Vm()
    {
        IOcrEngine Engine(EngineKind k) => k == EngineKind.Claude ? _claude : _codex;
        var vm = new OcrViewModel(new AssignmentRepository(_db), new RosterRepository(_db), new LinkRepository(_db), _ocr,
            new RedactionService(_ocr), new OcrRunner(_ocr, new AssignmentRepository(_db), new RosterRepository(_db), Engine, _gate, new FakeClock()), Engine, _gate,
            new SecretStore(Path.Combine(_dir, "secrets")), _dialogs, Work, _terminal, k => _cli.GetValueOrDefault(k));
        vm.Assignment = _a;
        return vm;
    }

    private sealed class FakeTerminal : ITerminalLauncher
    {
        public List<TerminalCommand> Launched { get; } = [];
        public string? Error { get; set; }

        public string? Launch(TerminalCommand command)
        {
            Launched.Add(command);
            return Error;
        }
    }

    [Fact]
    public void Install_and_login_open_the_official_commands_for_cli_engines_only()
    {
        var vm = Vm();
        Choose(vm, EngineKind.Gemini);
        Assert.False(vm.HasCliSetup);
        Assert.False(vm.InstallCliCommand.CanExecute(null));
        Assert.False(vm.LoginCliCommand.CanExecute(null));

        // Claude Code가 없으면: 설치 창에는 공식 설치 명령이 그대로 보인다. 로그인은 찾지 못했다고 알린다.
        Choose(vm, EngineKind.Claude);
        Assert.True(vm.HasCliSetup);
        Assert.Null(vm.CliPath);
        Assert.Contains("찾지 못했습니다", vm.CliText);
        vm.LoginCliCommand.Execute(null);
        Assert.Contains("[설치]", vm.Problem);
        Assert.Empty(_terminal.Launched);
        vm.InstallCliCommand.Execute(null);
        Assert.Contains(EngineSetup.ClaudeInstall, Assert.Single(_terminal.Launched).Script);
        Assert.Contains("ANTHROPIC_API_KEY", _terminal.Launched[0].RemoveEnvironment);
        Assert.Contains("설치 창을 열었습니다", vm.StatusMessage);

        // 설치 창이 안내하는 대로 바로 [로그인]을 누르면 다시 찾아, 찾은 실행 파일의 로그인 명령을 연다.
        _cli[EngineKind.Claude] = @"C:\Users\t'eacher\.local\bin\claude.exe";
        Assert.True(vm.LoginCliCommand.CanExecute(null));
        vm.LoginCliCommand.Execute(null);
        Assert.Null(vm.Problem);
        Assert.Equal(_cli[EngineKind.Claude], vm.CliPath);
        Assert.Contains("& $env:SONGEUL_CLI auth login\n", _terminal.Launched[1].Script);
        Assert.Equal(_cli[EngineKind.Claude], _terminal.Launched[1].SetEnvironment[EngineSetup.ProgramVariable]);

        // Codex는 앱 사본이든 CLI든 찾은 실행 파일로 codex login을 연다.
        _cli[EngineKind.Codex] = @"C:\Users\t\AppData\Local\OpenAI\Codex\bin\abc\codex.exe";
        Choose(vm, EngineKind.Codex);
        Assert.Contains(@"OpenAI\Codex\bin\abc\codex.exe", vm.CliText);
        vm.LoginCliCommand.Execute(null);
        Assert.Contains("& $env:SONGEUL_CLI login -c cli_auth_credentials_store=file\n", _terminal.Launched[2].Script);
        Assert.Equal(_cli[EngineKind.Codex], _terminal.Launched[2].SetEnvironment[EngineSetup.ProgramVariable]);
        Assert.Contains("OPENAI_API_KEY", _terminal.Launched[2].RemoveEnvironment);
        vm.InstallCliCommand.Execute(null);
        Assert.Contains(EngineSetup.CodexInstall, _terminal.Launched[3].Script);
    }

    [Fact]
    public void A_terminal_that_cannot_open_is_reported()
    {
        var vm = Vm();
        _terminal.Error = "PowerShell 창을 열지 못했습니다.";
        Choose(vm, EngineKind.Claude);
        vm.InstallCliCommand.Execute(null);
        Assert.Equal(_terminal.Error, vm.Problem);
    }

    private static void Choose(OcrViewModel vm, EngineKind kind) => vm.SelectedEngine = vm.EngineOptions.Single(o => o.Kind == kind);

    [Fact]
    public async Task Only_approved_redactions_are_sent()
    {
        var vm = Vm();
        Assert.Equal(3, vm.Pages.Count);
        Assert.All(vm.Pages, p => Assert.Equal("제거본 없음", p.RedactionLabel));
        Choose(vm, EngineKind.Claude);
        await vm.StartNewRunCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Problem);
        Assert.Empty(_ocr.Runs(_a.Id));

        await vm.PrepareRedactionsCommand.ExecuteAsync(null);
        Assert.All(vm.Pages, p => Assert.Equal("확인 필요", p.RedactionLabel));
        vm.ApproveCommand.Execute(vm.Pages[0]);
        vm.ToggleHoldCommand.Execute(vm.Pages[1]);
        _gate.Confirm(EngineKind.Claude, "fp-1");
        Choose(vm, EngineKind.Claude);
        await vm.StartNewRunCommand.ExecuteAsync(null);

        Assert.Single(_claude.Requests);
        Assert.Equal("완료", vm.Pages[0].OcrLabel);
        Assert.NotNull(vm.Pages[0].Result);
        Assert.Null(vm.SelectedEngine);
    }

    [Fact]
    public async Task Run_waits_for_data_use_confirmation_then_resumes()
    {
        var vm = Vm();
        await vm.PrepareRedactionsCommand.ExecuteAsync(null);
        vm.ApproveAllCommand.Execute(null);
        Choose(vm, EngineKind.Codex);
        vm.SelectedModel = vm.Models[0];
        await vm.StartNewRunCommand.ExecuteAsync(null);

        Assert.Equal(OcrRunner.NeedsDataUseConfirmation, vm.Problem);
        Assert.Empty(_codex.Requests);
        Assert.True(vm.NeedsDataUseConfirmation);
        Assert.Equal(EngineKind.Codex, vm.SelectedEngine!.Kind);

        vm.ConfirmDataUseCommand.Execute(null); // 체크 안 함 → 기록 안 됨
        Assert.True(vm.NeedsDataUseConfirmation);
        vm.DataUseChecked = true;
        vm.ConfirmDataUseCommand.Execute(null);
        Assert.False(vm.NeedsDataUseConfirmation);

        await vm.ResumeCommand.ExecuteAsync(null);
        Assert.Equal(3, _codex.Requests.Count);
        Assert.All(vm.Pages, p => Assert.Equal("완료", p.OcrLabel));

        vm.OpenDataUseLinkCommand.Execute(null);
        Assert.Contains("openai.com", Assert.Single(_dialogs.OpenedLinks));
    }

    [Fact]
    public async Task Unknown_page_after_restart_needs_acknowledgement_to_resend()
    {
        var vm = Vm();
        await vm.PrepareRedactionsCommand.ExecuteAsync(null);
        vm.ApproveAllCommand.Execute(null);
        var run = _ocr.CreateRun(_a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), vm.Pages.Select(p => p.Page.Id).ToList());
        _ocr.MarkSending(run.Id, vm.Pages[0].Page.Id);
        _ocr.RecoverInterrupted(); // 앱 재시작
        _gate.Confirm(EngineKind.Claude, "fp-1");

        vm = Vm();
        Assert.Equal("결과 미확인", vm.Pages[0].OcrLabel);
        Assert.Equal("일시정지", vm.SelectedRun!.StatusLabel);
        await vm.ResumeCommand.ExecuteAsync(null);
        Assert.Equal(2, _claude.Requests.Count);
        Assert.Equal("결과 미확인", vm.Pages[0].OcrLabel);

        // 다시 보내기 목록은 학생과 함께 미확인·실패 쪽만 보이고, 제거본 확인의 체크와 따로 고른다.
        var retry = Assert.Single(vm.RetryRows);
        Assert.Equal(vm.Pages[0].Page.Id, retry.Page.Id);
        Assert.False(retry.IsChecked);
        vm.CheckUnknownCommand.Execute(null);
        Assert.True(retry.RetryChecked);
        Assert.False(retry.IsChecked);
        await vm.RetryCheckedCommand.ExecuteAsync(null);
        Assert.Contains("사용량", vm.Problem);
        Assert.Equal(2, _claude.Requests.Count);

        vm.CheckUnknownCommand.Execute(null);
        vm.AcknowledgeDuplicateUsage = true;
        await vm.RetryCheckedCommand.ExecuteAsync(null);
        Assert.Equal(3, _claude.Requests.Count);
        Assert.All(vm.Pages, p => Assert.Equal("완료", p.OcrLabel));
        Assert.Empty(vm.RetryRows);
    }

    /// <summary>진행 보고를 보낸 스레드에서 바로 처리한다(실행은 쪽을 차례로 보내므로 순서가 지켜진다).</summary>
    private sealed class InlineContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }

    [Fact]
    public async Task Run_updates_live_progress_page_by_page()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new InlineContext());
        try
        {
            var vm = Vm();
            await vm.PrepareRedactionsCommand.ExecuteAsync(null);
            vm.ApproveAllCommand.Execute(null);
            _gate.Confirm(EngineKind.Claude, "fp-1");
            _claude.Script.Enqueue(_ => FakeEngine.Ok());
            _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.Other, "읽지 못함"));
            Choose(vm, EngineKind.Claude);
            var seen = new List<int>();
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(OcrViewModel.LiveDone)) seen.Add(vm.LiveDone);
            };

            await vm.StartNewRunCommand.ExecuteAsync(null);

            Assert.Equal([1, 2], seen);   // 끝날 때마다 바로 센다
            Assert.Equal(3, vm.LiveTotal);
            Assert.Equal(2, vm.LiveDone);
            Assert.Equal(1, vm.LiveFailed);
            Assert.Equal(3, vm.LiveLog.Count);
            Assert.Equal("완료", vm.LiveLog[0].State);   // 최근 것이 위
            Assert.Equal("실패", vm.LiveLog[1].State);
            Assert.Contains("실패 1", vm.LiveText);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public async Task Extra_rect_regenerates_and_needs_new_approval()
    {
        var vm = Vm();
        await vm.PrepareRedactionsCommand.ExecuteAsync(null);
        vm.ApproveAllCommand.Execute(null);
        vm.SelectedPage = vm.Pages[1];
        vm.AddExtraRect(new NormalizedRect(0.1, 0.3, 0.5, 0.05));

        var row = vm.Pages[1];
        Assert.Equal("확인 필요", row.RedactionLabel);
        Assert.Equal(2, row.Redaction!.AppliedRects.Count);
        Assert.Single(vm.SelectedExtraRects);
        vm.ClearExtraRectsCommand.Execute(null);
        Assert.Single(vm.Pages[1].Redaction!.AppliedRects);
    }

    [Fact]
    public async Task Redacted_pdf_contains_approved_pages()
    {
        var vm = Vm();
        await vm.PrepareRedactionsCommand.ExecuteAsync(null);
        vm.ApproveAllCommand.Execute(null);
        _dialogs.SavePath = Path.Combine(_dir, "out.pdf");
        vm.SaveRedactedPdfCommand.Execute(null);
        Assert.True(File.Exists(_dialogs.SavePath));
        Assert.Equal(3, PdfPageRenderer.RenderToPng(_dialogs.SavePath, Path.Combine(_dir, "r{0}.png"), 30).Count);
    }

    /// <summary>승인 뒤 제거본 파일이 바뀌면(다른 프로그램이 원본으로 덮어쓰는 등) 제거본 PDF에 넣지 않는다.</summary>
    [Fact]
    public async Task Redacted_pdf_refuses_a_page_changed_after_approval()
    {
        var vm = Vm();
        await vm.PrepareRedactionsCommand.ExecuteAsync(null);
        vm.ApproveAllCommand.Execute(null);
        File.AppendAllText(vm.Pages[1].Redaction!.RedactedPath!, "changed");
        _dialogs.SavePath = Path.Combine(_dir, "tampered.pdf");
        vm.SaveRedactedPdfCommand.Execute(null);
        Assert.False(File.Exists(_dialogs.SavePath));
        Assert.Contains("바뀌었습니다", vm.Problem);
    }

    [Fact]
    public void Gemini_key_is_stored_protected()
    {
        var vm = Vm();
        Choose(vm, EngineKind.Gemini);
        Assert.True(vm.IsGemini);
        Assert.False(vm.HasGeminiKey);
        vm.GeminiKeyInput = "AIza-test";
        vm.SaveGeminiKeyCommand.Execute(null);
        Assert.True(vm.HasGeminiKey);
        Assert.Null(vm.GeminiKeyInput);
    }

    [Fact]
    public async Task New_run_skips_done_and_needs_ack_for_unknown()
    {
        var vm = Vm();
        await vm.PrepareRedactionsCommand.ExecuteAsync(null);
        vm.ApproveAllCommand.Execute(null);
        _gate.Confirm(EngineKind.Claude, "fp-1");
        _claude.Script.Enqueue(_ => FakeEngine.Ok());
        _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.NoResponse, "timeout"));
        _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.QuotaExceeded, "limit"));
        Choose(vm, EngineKind.Claude);
        await vm.StartNewRunCommand.ExecuteAsync(null);
        Assert.Equal(["완료", "결과 미확인", "보낼 차례"], vm.Pages.Select(p => p.OcrLabel));

        // 다른 엔진으로 남은 쪽: 결과 미확인 쪽은 빼고, 완료 쪽도 빼고 보낸다.
        _gate.Confirm(EngineKind.Codex, "fp-1");
        Choose(vm, EngineKind.Codex);
        await vm.StartNewRunCommand.ExecuteAsync(null);
        Assert.Single(_codex.Requests);

        // 결과 미확인 쪽을 체크하면 사용량 확인이 필요하다.
        vm.Pages[1].IsChecked = true;
        Choose(vm, EngineKind.Codex);
        await vm.StartNewRunCommand.ExecuteAsync(null);
        Assert.Contains("사용량", vm.Problem);
        Assert.Single(_codex.Requests);
        vm.Pages[1].IsChecked = true;
        vm.AcknowledgeDuplicateUsage = true;
        Choose(vm, EngineKind.Codex);
        await vm.StartNewRunCommand.ExecuteAsync(null);
        Assert.Equal(2, _codex.Requests.Count);
        Assert.All(vm.Pages, p => Assert.NotNull(p.Result));
    }

    [Fact]
    public async Task Student_data_in_question_rules_blocks_sending()
    {
        var roster = new RosterRepository(_db);
        roster.Apply(_a.Term, Core.Roster.RosterDiff.Compute([], [new Core.Roster.IncomingRosterRow(new Core.Roster.ValidRosterRow(2, "0207", "김가상", null, null, null, "2-2", false), "2-2")]), Core.Roster.RosterApplyOptions.None);
        var leaky = _a with { Settings = new AssignmentSettings(1, null, _a.Settings.Regions, [new QuestionSpec("1", "김가상은 제외")]) };
        new AssignmentRepository(_db).Update(leaky);
        var vm = Vm();
        vm.Assignment = leaky;
        await vm.PrepareRedactionsCommand.ExecuteAsync(null);
        vm.ApproveAllCommand.Execute(null);
        _gate.Confirm(EngineKind.Claude, "fp-1");
        Choose(vm, EngineKind.Claude);
        await vm.StartNewRunCommand.ExecuteAsync(null);
        Assert.Contains("학생 이름", vm.Problem);
        Assert.Empty(_claude.Requests);
        Assert.Contains("김가상", vm.OutgoingInstruction);
    }
}
