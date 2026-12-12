using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Ocr;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Recognition;

namespace Songeul.Infrastructure.Tests.Ocr;

public sealed class OcrRunnerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-run-{Guid.NewGuid():N}");
    private readonly OcrRepository _repo;
    private readonly AssignmentRepository _assignments;
    private readonly Database _db;
    private readonly Assignment _a;
    private readonly AssignmentPaths _paths;
    private readonly List<ScanPage> _pages = [];
    private readonly FakeEngine _claude = new(EngineKind.Claude);
    private readonly FakeEngine _gemini = new(EngineKind.Gemini);
    private readonly DataUseGate _gate = new();
    private readonly FakeClock _clock = new();
    private readonly RedactionService _redactions;
    private static readonly OcrRunSettings Claude = new(EngineKind.Claude, "sonnet", "low");

    public OcrRunnerTests()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        _db = db;
        new RosterRepository(db).AddTerm(new Term(2026, 1));
        _a = new Assignment(Guid.NewGuid(), new Term(2026, 1), "과제", new DateOnly(2026, 5, 1), ["2-2"],
            new AssignmentSettings(1, null, [new Region(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.04, 0.3, 0.05))], [new QuestionSpec("1", null)]));
        var assignments = new AssignmentRepository(db);
        _assignments = assignments;
        assignments.Create(_a, []);
        _repo = new OcrRepository(db);
        _redactions = new RedactionService(_repo);
        _paths = AssignmentFolders.For(Path.Combine(_dir, "work"), _a);
        var src = Path.Combine(_dir, "src.png");
        SyntheticText.Page(src, [(0.6, 0.04, 0.3, 0.05, "가상학생", true), (0.1, 0.3, 0.5, 0.05, "산소", false)]);
        for (var i = 0; i < 3; i++)
        {
            var work = Path.Combine(_paths.Pending, $"{i}.png");
            Directory.CreateDirectory(_paths.Pending);
            File.Copy(src, work);
            var page = new ScanPage(Guid.NewGuid(), _a.Id, i + 1, src, null, work, false);
            _pages.Add(page);
            _redactions.SetApproved(_redactions.Prepare(_a, _paths, page, 0), true);
        }
        assignments.AddPages(_pages);
        _gate.Confirm(EngineKind.Claude, "fp-1");
        _gate.Confirm(EngineKind.Gemini, "fp-1");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private OcrRunner Runner() => new(_repo, _assignments, new RosterRepository(_db), k => k == EngineKind.Claude ? _claude : _gemini, _gate, _clock);

    private List<Guid> Ids => _pages.Select(p => p.Id).ToList();

    private IEnumerable<OcrPageState> States(Guid run) => _repo.RunPages(run).Select(p => p.State);

    [Fact]
    public async Task Sends_only_redacted_png_with_random_code_and_completes()
    {
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);

        Assert.Equal(OcrRunStatus.Completed, end.Status);
        Assert.All(States(run.Id), s => Assert.Equal(OcrPageState.Done, s));
        Assert.Equal(3, _claude.Requests.Count);
        var codes = _repo.Redactions(_a.Id).Select(r => r.Code).ToHashSet();
        Assert.All(_claude.Requests, r => Assert.Contains(r.Code, codes));
        Assert.All(_claude.Requests, r => Assert.Equal(Claude, r.Settings));
        Assert.Equal(File.ReadAllBytes(_repo.Redactions(_a.Id)[0].RedactedPath!).Length, _claude.Requests[0].Png.Length);
    }

    [Fact]
    public async Task Unconfirmed_data_use_waits_without_sending()
    {
        _claude.Fingerprint = "other-account";
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);

        Assert.Equal((OcrRunStatus.Paused, OcrRunner.NeedsDataUseConfirmation), (end.Status, end.Reason));
        Assert.Empty(_claude.Requests);
        _gate.Confirm(EngineKind.Claude, "other-account");
        Assert.Equal(OcrRunStatus.Completed, (await Runner().RunAsync(run.Id, _a, null, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task Unapproved_or_held_page_is_not_sent()
    {
        var reds = _repo.Redactions(_a.Id);
        _redactions.SetApproved(reds.Single(r => r.PageId == _pages[0].Id), false);
        _redactions.SetHeld(reds.Single(r => r.PageId == _pages[1].Id), true);
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);

        Assert.Equal([OcrPageState.Failed, OcrPageState.Failed, OcrPageState.Done], States(run.Id));
        Assert.Single(_claude.Requests);
    }

    [Fact]
    public async Task Rate_limit_waits_then_succeeds()
    {
        _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.RateLimited, "429", TimeSpan.FromSeconds(7)));
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);

        Assert.Equal(OcrRunStatus.Completed, end.Status);
        Assert.Contains(TimeSpan.FromSeconds(7), _clock.Delays);
        Assert.Equal(4, _claude.Requests.Count);
        Assert.Equal(1, _repo.RunPages(run.Id)[0].Retries);
    }

    [Fact]
    public async Task Persistent_rate_limit_pauses_after_two_retries()
    {
        // 쪽마다 최대 2회 재시도: 세 쪽이 두 번씩 제한된 뒤 첫 쪽의 세 번째 제한에서 멈춘다.
        for (var i = 0; i < 7; i++) _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.RateLimited, "429", TimeSpan.FromSeconds(5)));
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);

        Assert.Equal(OcrRunStatus.Paused, end.Status);
        Assert.Equal(7, _claude.Requests.Count);
        Assert.Equal([OcrPageState.Pending, OcrPageState.Waiting, OcrPageState.Waiting], States(run.Id));
        Assert.Equal([2, 2, 2], _repo.RunPages(run.Id).Select(p => p.Retries));
    }

    [Fact]
    public async Task Quota_pauses_and_resume_skips_done_pages()
    {
        _claude.Script.Enqueue(_ => FakeEngine.Ok());
        _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.QuotaExceeded, "usage limit"));
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);
        Assert.Equal(OcrRunStatus.Paused, end.Status);
        Assert.Contains("한도", end.Reason);
        Assert.Equal([OcrPageState.Done, OcrPageState.Pending, OcrPageState.Pending], States(run.Id));

        _claude.Requests.Clear();
        Assert.Equal(OcrRunStatus.Completed, (await Runner().RunAsync(run.Id, _a, null, CancellationToken.None)).Status);
        Assert.Equal(2, _claude.Requests.Count);
    }

    [Fact]
    public async Task App_crash_mid_send_leaves_unknown_which_resume_does_not_resend()
    {
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        _repo.MarkSending(run.Id, _pages[0].Id); // 앱이 이 상태로 꺼졌다
        Assert.Equal(1, _repo.RecoverInterrupted());

        await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);

        Assert.Equal([OcrPageState.Unknown, OcrPageState.Done, OcrPageState.Done], States(run.Id));
        Assert.Equal(2, _claude.Requests.Count);

        _repo.ResetForRetry(run.Id, [_pages[0].Id]);
        await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);
        Assert.All(States(run.Id), s => Assert.Equal(OcrPageState.Done, s));
        Assert.Equal(3, _claude.Requests.Count);
    }

    [Fact]
    public async Task Pausing_during_a_call_marks_that_page_unknown()
    {
        using var cts = new CancellationTokenSource();
        _claude.Hang = async ct => { await cts.CancelAsync(); ct.ThrowIfCancellationRequested(); };
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, cts.Token);

        Assert.Equal((OcrRunStatus.Paused, OcrRunner.TeacherPaused), (end.Status, end.Reason));
        Assert.Equal([OcrPageState.Unknown, OcrPageState.Pending, OcrPageState.Pending], States(run.Id));
    }

    [Fact]
    public async Task Two_no_responses_in_a_row_pause()
    {
        _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.NoResponse, "timeout"));
        _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.NoResponse, "timeout"));
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);
        Assert.Equal((OcrRunStatus.Paused, OcrRunner.RepeatedNoResponse), (end.Status, end.Reason));
        Assert.Equal([OcrPageState.Unknown, OcrPageState.Unknown, OcrPageState.Pending], States(run.Id));
    }

    [Fact]
    public async Task Remaining_pages_move_to_new_run_on_other_engine()
    {
        _claude.Script.Enqueue(_ => FakeEngine.Ok());
        _claude.Script.Enqueue(_ => OcrOutcome.Fail(OcrFailureKind.QuotaExceeded, "limit"));
        var old = _repo.CreateRun(_a.Id, Claude, Ids);
        await Runner().RunAsync(old.Id, _a, null, CancellationToken.None);

        var remaining = _repo.RunPages(old.Id).Where(p => p.State != OcrPageState.Done).Select(p => p.PageId).ToList();
        var fresh = _repo.CreateRun(_a.Id, new OcrRunSettings(EngineKind.Gemini, "gemini-2.5-flash", null), remaining);
        await Runner().RunAsync(fresh.Id, _a, null, CancellationToken.None);

        Assert.Equal(2, _gemini.Requests.Count);
        Assert.Equal(2, _claude.Requests.Count);
        Assert.Equal(3, _repo.LatestResults(_a.Id).Count);
        Assert.Equal(OcrRunStatus.Completed, _repo.GetRun(old.Id)!.Status);
    }

    [Fact]
    public async Task Box_recognition_uses_run_settings_and_crop()
    {
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var outcome = await Runner().RecognizeBoxAsync(run, _a, _pages[0].Id, new NormalizedRect(0.1, 0.3, 0.5, 0.05), CancellationToken.None);
        Assert.True(outcome.Succeeded);
        var req = Assert.Single(_claude.Requests);
        Assert.True(req.IsCrop);
        Assert.Equal(0, req.PageIndex);   // 다른 쪽에 자리를 정한 문항은 지시문에서 뺀다
        Assert.Equal(Claude, req.Settings);
        Assert.True(req.Png.Length < File.ReadAllBytes(_repo.Redactions(_a.Id)[0].RedactedPath!).Length);
    }

    [Fact]
    public void Changing_privacy_region_requires_new_approval()
    {
        var r = _repo.Redactions(_a.Id).Single(x => x.PageId == _pages[0].Id);
        Assert.True(RedactionService.IsCurrent(r, _a, 0));
        var changed = _a with { Settings = new AssignmentSettings(1, null, [new Region(RegionKind.Privacy, 0, new NormalizedRect(0.5, 0.04, 0.4, 0.05))]) };
        Assert.False(RedactionService.IsCurrent(r, changed, 0));
        var again = _redactions.Prepare(changed, _paths, _pages[0], 0);
        Assert.False(again.Approved);
        Assert.Equal(r.Code, again.Code);

        var withExtra = _redactions.Prepare(changed, _paths, _pages[0], 0, [new NormalizedRect(0.1, 0.8, 0.2, 0.1)]);
        Assert.Equal(2, withExtra.AppliedRects.Count);
    }

    [Fact]
    public async Task Region_changed_after_approval_is_not_sent()
    {
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        _assignments.Update(_a with { Settings = new AssignmentSettings(1, null, [new Region(RegionKind.Privacy, 0, new NormalizedRect(0.5, 0.0, 0.5, 0.2))]) });

        await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);

        Assert.Empty(_claude.Requests);
        Assert.All(_repo.RunPages(run.Id), p => Assert.Contains("다시 확인", p.Error));
    }

    [Fact]
    public async Task Changed_file_after_approval_is_not_sent()
    {
        var red = _repo.Redactions(_a.Id).Single(r => r.PageId == _pages[0].Id);
        File.WriteAllBytes(red.RedactedPath!, File.ReadAllBytes(_pages[0].WorkingPath)); // 승인한 뒤 내용이 바뀜
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);
        Assert.Equal(OcrPageState.Failed, _repo.RunPages(run.Id)[0].State);
        Assert.Equal(2, _claude.Requests.Count);
    }

    [Fact]
    public async Task Box_recognition_refuses_held_page()
    {
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        _redactions.SetHeld(_repo.Redactions(_a.Id).Single(r => r.PageId == _pages[0].Id), true);
        var outcome = await Runner().RecognizeBoxAsync(run, _a, _pages[0].Id, new NormalizedRect(0.1, 0.3, 0.5, 0.05), CancellationToken.None);
        Assert.False(outcome.Succeeded);
        Assert.Empty(_claude.Requests);
    }

    [Fact]
    public async Task Account_switch_mid_run_pauses_before_next_send()
    {
        _claude.Script.Enqueue(_ => { _claude.Fingerprint = "someone-else"; return FakeEngine.Ok(); });
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);
        Assert.Equal((OcrRunStatus.Paused, OcrRunner.NeedsDataUseConfirmation), (end.Status, end.Reason));
        Assert.Single(_claude.Requests);
        Assert.Equal("fp-1", _claude.Requests[0].ExpectedFingerprint);
    }

    [Fact]
    public async Task Engine_exception_leaves_unknown_not_sending()
    {
        _claude.Script.Enqueue(_ => throw new InvalidOperationException("boom"));
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);
        Assert.Equal(OcrRunStatus.Paused, end.Status);
        Assert.Equal([OcrPageState.Unknown, OcrPageState.Pending, OcrPageState.Pending], States(run.Id));
    }

    [Fact]
    public void Regenerated_redaction_uses_new_file()
    {
        var before = _repo.Redactions(_a.Id).Single(r => r.PageId == _pages[0].Id);
        var after = _redactions.Prepare(_a, _paths, _pages[0], 0, [new NormalizedRect(0.1, 0.8, 0.2, 0.1)]);
        Assert.NotEqual(before.RedactedPath, after.RedactedPath);
        Assert.False(File.Exists(before.RedactedPath));
        Assert.Null(after.ApprovedSha);
    }

    [Fact]
    public async Task Question_rule_edited_mid_run_with_path_pauses()
    {
        var run = _repo.CreateRun(_a.Id, Claude, Ids);
        _assignments.Update(_a with { Settings = new AssignmentSettings(1, null, _a.Settings.Regions, [new QuestionSpec("1", @"C:\Users\teacher\명단.xlsx 참고")]) });
        var end = await Runner().RunAsync(run.Id, _a, null, CancellationToken.None);
        Assert.Equal(OcrRunStatus.Paused, end.Status);
        Assert.Contains("경로", end.Reason);
        Assert.Empty(_claude.Requests);
    }

    [Fact]
    public void Secret_store_round_trips_and_clears()
    {
        var store = new SecretStore(Path.Combine(_dir, "secrets"));
        store.Set("gemini", " KEY-1 ");
        Assert.Equal("KEY-1", store.Get("gemini"));
        Assert.DoesNotContain("KEY-1", File.ReadAllText(Path.Combine(_dir, "secrets", "gemini.bin")));
        store.Set("gemini", null);
        Assert.Null(store.Get("gemini"));
    }
}
