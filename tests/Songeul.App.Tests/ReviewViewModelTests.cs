using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Ocr;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Ocr;
using Songeul.Infrastructure.Tests.Recognition;

namespace Songeul.App.Tests;

public sealed class ReviewViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-rvm-{Guid.NewGuid():N}");
    private readonly Database _db;
    private readonly Assignment _a;
    private readonly OcrRepository _ocr;
    private readonly AssignmentRepository _assignments;
    private readonly RosterRepository _roster;
    private readonly LinkRepository _links;
    private readonly FakeEngine _claude = new(EngineKind.Claude);
    private readonly DataUseGate _gate = new();
    private readonly FakeDialogs _dialogs = new();
    private static readonly Term T = new(2026, 1);

    public ReviewViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new Database(Path.Combine(_dir, "app.db"));
        _db.Migrate();
        _roster = new RosterRepository(_db);
        _roster.AddTerm(T);
        _roster.Apply(T, RosterDiff.Compute([], [new IncomingRosterRow(new ValidRosterRow(2, "0201", "가상가", null, null, null, "2-2", false), "2-2")]), RosterApplyOptions.None);
        _a = new Assignment(Guid.NewGuid(), T, "검토 과제", new DateOnly(2026, 5, 1), ["2-2"],
            new AssignmentSettings(1, null, [new Region(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.04, 0.3, 0.05))]));
        _assignments = new AssignmentRepository(_db);
        _assignments.Create(_a, _roster.Load(T).Select(s => s.StudentId).ToList());
        var src = Path.Combine(_dir, "scan", "s1.jpg");
        SyntheticText.Page(src, [(0.6, 0.04, 0.3, 0.05, "가상가", true), (0.1, 0.3, 0.5, 0.05, "산소", false)]);
        new ScanImporter(_assignments).Import(_a, AssignmentFolders.For(Work, _a), [src]);
        _ocr = new OcrRepository(_db);
        _links = new LinkRepository(_db);
        _gate.Confirm(EngineKind.Claude, "fp-1");
    }

    private string Work => Path.Combine(_dir, "work");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private Core.Scans.ScanPage Page => _assignments.Pages(_a.Id)[0];

    private ReviewViewModel Vm()
    {
        var reviews = new ReviewRepository(_db);
        var runner = new OcrRunner(_ocr, _assignments, _roster, _ => _claude, _gate, new FakeClock());
        var vm = new ReviewViewModel(new SubmissionOverview(_assignments, _links, _ocr, _roster, reviews), reviews, _ocr, runner, new FileArchiver(_db), _dialogs, Work);
        vm.Assignment = _a;
        return vm;
    }

    private void OcrDone()
    {
        var red = new RedactionService(_ocr);
        red.SetApproved(red.Prepare(_a, AssignmentFolders.For(Work, _a), Page, 0), true);
        var run = _ocr.CreateRun(_a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", "low"), [Page.Id]);
        _ocr.MarkSending(run.Id, Page.Id);
        _ocr.SaveSuccess(run.Id, Page.Id, new OcrPageResult("1. 산소", [new OcrItem("1", "산소", false), new OcrItem("2", "[판독 불가]", true)]), new OcrUsage("claude-x", 1, 1));
    }

    [Fact]
    public void Edits_are_saved_and_reloaded()
    {
        OcrDone();
        var vm = Vm();
        var item = vm.SelectedPage!.Items.Single(i => i.Label == "2");
        Assert.True(item.Illegible);
        item.Text = "수소";
        Assert.True(item.IsEdited);
        vm.SaveEditsCommand.Execute(null);

        var again = Vm();
        Assert.Equal("수소", again.SelectedPage!.Items.Single(i => i.Label == "2").Text);
        Assert.True(again.SelectedPage.Items.Single(i => i.Label == "2").IsEdited);
        again.RevertEditsCommand.Execute(null);
        again.SaveEditsCommand.Execute(null);
        Assert.Empty(new ReviewRepository(_db).Edits([Page.Id]));
    }

    [Fact]
    public async Task Box_recognition_uses_result_settings_and_applies_to_item()
    {
        OcrDone();
        _claude.Script.Enqueue(r => OcrOutcome.Success(new OcrPageResult("헬륨", [new OcrItem("2", "헬륨", false)]), new OcrUsage(null, null, null)));
        var vm = Vm();
        await vm.RecognizeBoxAsync(new NormalizedRect(0.1, 0.3, 0.5, 0.05));
        var req = Assert.Single(_claude.Requests);
        Assert.True(req.IsCrop);
        Assert.Equal(new OcrRunSettings(EngineKind.Claude, "sonnet", "low"), req.Settings);
        vm.BoxTarget = "2";
        vm.ApplyBoxCommand.Execute(null);
        Assert.Equal("헬륨", vm.SelectedPage!.Items.Single(i => i.Label == "2").Text);
    }

    [Fact]
    public async Task Review_shows_only_chosen_questions_and_marks_the_ones_ocr_missed()
    {
        OcrDone();
        var vm = Vm();
        vm.Assignment = _a with { Settings = new AssignmentSettings(1, null, _a.Settings.Regions, [new QuestionSpec("1", null), new QuestionSpec("느낀 점", null)]) };

        Assert.Equal([("1", false), ("느낀 점", true)], vm.SelectedPage!.Items.Select(i => (i.Label, i.NotRead)));
        Assert.True(vm.SelectedSubmission!.HasIssue);

        // 빠진 문항은 박스로 다시 읽어 채운다. 박스 안 다른 문항의 답은 섞지 않는다.
        _claude.Script.Enqueue(r => OcrOutcome.Success(new OcrPageResult("느낀 점 좋았다 3 다른 답", [new OcrItem("느낀 점", "좋았다", false), new OcrItem("3", "다른 답", false)]), new OcrUsage(null, null, null)));
        await vm.RecognizeBoxAsync(new NormalizedRect(0.1, 0.3, 0.5, 0.05));
        vm.BoxTarget = "느낀 점";
        vm.ApplyBoxCommand.Execute(null);
        vm.SaveEditsCommand.Execute(null);
        Assert.Equal("좋았다", vm.SelectedSubmission!.Info.FinalAnswers()["느낀 점"]);
        Assert.Equal(["1", "느낀 점"], vm.SelectedSubmission.Info.FinalAnswers().Keys);
    }

    [Fact]
    public async Task Box_with_other_question_asks_before_replacing_the_answer()
    {
        OcrDone();
        _claude.Script.Enqueue(r => OcrOutcome.Success(new OcrPageResult("다른 답", [new OcrItem("3", "다른 답", false)]), new OcrUsage(null, null, null)));
        var vm = Vm();
        await vm.RecognizeBoxAsync(new NormalizedRect(0.1, 0.3, 0.5, 0.05));
        vm.BoxTarget = "1";
        _dialogs.ConfirmAnswer = false;
        vm.ApplyBoxCommand.Execute(null);
        Assert.Equal("산소", vm.SelectedPage!.Items.Single(i => i.Label == "1").Text);
        Assert.NotNull(vm.BoxResult);   // 다른 문항을 고를 수 있게 결과는 남는다
        _dialogs.ConfirmAnswer = true;
        vm.ApplyBoxCommand.Execute(null);
        Assert.Equal("다른 답", vm.SelectedPage!.Items.Single(i => i.Label == "1").Text);
    }

    [Fact]
    public async Task Box_recognition_without_result_explains()
    {
        var vm = Vm();
        await vm.RecognizeBoxAsync(new NormalizedRect(0.1, 0.3, 0.5, 0.05));
        Assert.Contains("OCR 결과가 없어", vm.Problem);
    }

    [Fact]
    public void Archive_moves_linked_and_done_submission()
    {
        OcrDone();
        _links.Confirm(_a.Id, Page.Id, _roster.Load(T)[0].StudentId);
        var vm = Vm();
        Assert.Equal("처리됨", vm.SelectedSubmission!.FolderLabel);
        Assert.True(vm.SelectedSubmission.NeedsArchive);
        vm.ArchiveCommand.Execute(null);
        Assert.False(vm.SelectedSubmission!.NeedsArchive);
        Assert.Equal(Path.Combine(AssignmentFolders.For(Work, _a).Done, "0201_가상가_검토 과제.jpg"), Page.WorkingPath);
        Assert.True(File.Exists(Page.WorkingPath));
    }
}
