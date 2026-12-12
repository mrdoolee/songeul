using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Ocr;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Tests.Storage;

public sealed class OcrRepositoryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"songeul-ocr-{Guid.NewGuid():N}.db");
    private readonly OcrRepository _repo;
    private readonly Guid _a = Guid.NewGuid();
    private static readonly OcrRunSettings Claude = new(EngineKind.Claude, "sonnet", "low");
    private static readonly OcrRunSettings Gemini = new(EngineKind.Gemini, "gemini-2.5-flash", null);
    private static readonly OcrPageResult Result = new("전문", [new OcrItem("1", "산소", false)]);

    public OcrRepositoryTests()
    {
        var db = new Database(_path);
        db.Migrate();
        new RosterRepository(db).AddTerm(new Term(2026, 1));
        new AssignmentRepository(db).Create(new Assignment(_a, new Term(2026, 1), "과제", new DateOnly(2026, 5, 1), ["2-2"], new AssignmentSettings(1, null, [])), []);
        _repo = new OcrRepository(db);
    }

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    [Fact]
    public void Redaction_round_trips_and_updates()
    {
        var page = Guid.NewGuid();
        var r = new PageRedaction(page, _a, "abc123", [new NormalizedRect(0.1, 0.1, 0.2, 0.2)], [new NormalizedRect(0, 0, 0.5, 0.1)], @"C:\x\abc123.png", null, false);
        _repo.SaveRedaction(r);
        var loaded = Assert.Single(_repo.Redactions(_a));
        Assert.Equal(r.Code, loaded.Code);
        Assert.Equal(r.ExtraRects, loaded.ExtraRects);
        Assert.Equal(r.AppliedRects, loaded.AppliedRects);

        _repo.SaveRedaction(r with { ApprovedSha = "abc", Held = true });
        Assert.True(Assert.Single(_repo.Redactions(_a)).Approved);
        Assert.True(_repo.Redactions(_a)[0].Held);
    }

    [Fact]
    public void Run_settings_and_page_order_are_stored()
    {
        var pages = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var run = _repo.CreateRun(_a, Claude, pages);

        Assert.Equal(Claude, _repo.GetRun(run.Id)!.Settings);
        Assert.Equal(pages, _repo.RunPages(run.Id).Select(p => p.PageId));
        Assert.All(_repo.RunPages(run.Id), p => Assert.Equal(OcrPageState.Pending, p.State));
    }

    [Fact]
    public void Success_stores_result_and_usage()
    {
        var page = Guid.NewGuid();
        var run = _repo.CreateRun(_a, Claude, [page]);
        _repo.MarkSending(run.Id, page);
        _repo.SaveSuccess(run.Id, page, Result, new OcrUsage("claude-sonnet-x", 100, 20));

        var p = Assert.Single(_repo.RunPages(run.Id));
        Assert.Equal(OcrPageState.Done, p.State);
        Assert.Equal(Result.Items, p.Result!.Items);
        Assert.Equal("claude-sonnet-x", p.Usage!.ActualModel);
        var latest = _repo.LatestResults(_a)[page];
        Assert.Equal(Claude, latest.Settings);
    }

    [Fact]
    public void Restart_turns_sending_into_unknown_and_pauses_run()
    {
        var pages = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var run = _repo.CreateRun(_a, Claude, pages);
        _repo.MarkSending(run.Id, pages[0]);
        _repo.SaveSuccess(run.Id, pages[0], Result, new OcrUsage(null, null, null));
        _repo.MarkSending(run.Id, pages[1]);

        Assert.Equal(1, _repo.RecoverInterrupted());

        var states = _repo.RunPages(run.Id).Select(p => p.State).ToList();
        Assert.Equal([OcrPageState.Done, OcrPageState.Unknown, OcrPageState.Pending], states);
        Assert.Equal(OcrRunStatus.Paused, _repo.GetRun(run.Id)!.Status);
        Assert.Equal(OcrRepository.InterruptedReason, _repo.GetRun(run.Id)!.PauseReason);
    }

    [Fact]
    public void Waiting_keeps_retries_and_next_attempt()
    {
        var page = Guid.NewGuid();
        var run = _repo.CreateRun(_a, Claude, [page]);
        var at = new DateTime(2026, 11, 25, 10, 0, 30, DateTimeKind.Local);
        _repo.MarkWaiting(run.Id, page, 2, at, "429");
        var p = Assert.Single(_repo.RunPages(run.Id));
        Assert.Equal((OcrPageState.Waiting, 2, at), (p.State, p.Retries, p.NextAttemptAt!.Value));
    }

    [Fact]
    public void Retry_resets_only_chosen_unknown_or_failed_pages()
    {
        var pages = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var run = _repo.CreateRun(_a, Claude, pages);
        _repo.MarkUnknown(run.Id, pages[0], "timeout");
        _repo.MarkUnknown(run.Id, pages[1], "timeout");
        _repo.MarkSending(run.Id, pages[2]);
        _repo.SaveSuccess(run.Id, pages[2], Result, new OcrUsage(null, null, null));
        _repo.SetRunStatus(run.Id, OcrRunStatus.Completed, null);

        Assert.Equal(1, _repo.ResetForRetry(run.Id, [pages[0], pages[2]]));

        Assert.Equal([OcrPageState.Pending, OcrPageState.Unknown, OcrPageState.Done], _repo.RunPages(run.Id).Select(p => p.State));
        Assert.Equal(OcrRunStatus.Paused, _repo.GetRun(run.Id)!.Status);
    }

    [Fact]
    public void New_run_moves_unfinished_pages_from_old_run()
    {
        var pages = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var old = _repo.CreateRun(_a, Claude, pages);
        _repo.MarkSending(old.Id, pages[0]);
        _repo.SaveSuccess(old.Id, pages[0], Result, new OcrUsage(null, null, null));
        _repo.MarkUnknown(old.Id, pages[1], "timeout");
        _repo.SetRunStatus(old.Id, OcrRunStatus.Paused, "한도");

        var fresh = _repo.CreateRun(_a, Gemini, [pages[1], pages[2]]);

        Assert.Equal([OcrPageState.Done, OcrPageState.Moved, OcrPageState.Moved], _repo.RunPages(old.Id).Select(p => p.State));
        Assert.Equal(OcrRunStatus.Completed, _repo.GetRun(old.Id)!.Status);
        Assert.Equal(2, _repo.RunPages(fresh.Id).Count);
        Assert.Equal(Gemini, _repo.Runs(_a)[0].Settings);
    }

    [Fact]
    public void Latest_result_is_most_recent_done()
    {
        var page = Guid.NewGuid();
        var first = _repo.CreateRun(_a, Claude, [page]);
        _repo.MarkSending(first.Id, page);
        _repo.SaveSuccess(first.Id, page, Result, new OcrUsage(null, null, null));
        Thread.Sleep(5);
        var second = _repo.CreateRun(_a, Gemini, [page]);
        _repo.MarkSending(second.Id, page);
        _repo.SaveSuccess(second.Id, page, Result with { FullText = "새 전문" }, new OcrUsage(null, null, null));

        Assert.Equal("새 전문", _repo.LatestResults(_a)[page].Result.FullText);
        Assert.Equal(EngineKind.Gemini, _repo.LatestResults(_a)[page].Settings.Engine);
    }

    [Fact]
    public void Late_result_does_not_overwrite_moved_page()
    {
        var page = Guid.NewGuid();
        var old = _repo.CreateRun(_a, Claude, [page]);
        _repo.MarkSending(old.Id, page);
        _repo.MarkUnknown(old.Id, page, "timeout");
        _repo.CreateRun(_a, Gemini, [page]); // 옮김
        Assert.False(_repo.SaveSuccess(old.Id, page, Result, new OcrUsage(null, null, null)));
        Assert.Equal(OcrPageState.Moved, _repo.RunPages(old.Id)[0].State);
    }
}
