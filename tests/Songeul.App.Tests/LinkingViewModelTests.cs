using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Matching;
using Songeul.Core.Roster;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Recognition;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Scans;

namespace Songeul.App.Tests;

/// <summary>쪽 순번별로 정해 둔 값을 돌려주는 가짜 리더.</summary>
internal sealed class FakeReader(Dictionary<int, IdFieldReading> bySequence) : ISubmissionReader
{
    public int Calls { get; private set; }
    public Dictionary<int, IReadOnlyList<string>> Conflicts { get; } = [];
    public HashSet<int> Broken { get; } = [];
    public Action<ScanPage>? OnRead { get; set; }

    public SubmissionReading Read(Assignment assignment, IReadOnlyList<ScanPage> pages)
    {
        Calls++;
        OnRead?.Invoke(pages[0]);
        if (Broken.Contains(pages[0].Sequence)) throw new System.Runtime.InteropServices.COMException("디코드 실패");
        var reading = bySequence.GetValueOrDefault(pages[0].Sequence, new IdFieldReading(null, null, null, null, null));
        return new SubmissionReading(reading, [new FieldRead(RegionKind.Name, 0, reading.Name ?? "", 0.9)], Conflicts.GetValueOrDefault(pages[0].Sequence));
    }
}

public sealed class LinkingViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-lvm-{Guid.NewGuid():N}");
    private readonly AssignmentRepository _assignments;
    private readonly RosterRepository _roster;
    private readonly LinkRepository _links;
    private readonly Assignment _a;
    private static readonly Term T = new(2026, 1);

    public LinkingViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        _roster = new RosterRepository(db);
        _roster.AddTerm(T);
        IncomingRosterRow Row(string sn, string name, int n) => new(new ValidRosterRow(2, sn, name, 2, 2, n, null, false), "2-2");
        _roster.Apply(T, RosterDiff.Compute([], [Row("2201", "가상하나", 1), Row("2202", "가상두리", 2)]), RosterApplyOptions.None);
        _assignments = new AssignmentRepository(db);
        _links = new LinkRepository(db);
        _a = new Assignment(Guid.NewGuid(), T, "과제", new DateOnly(2026, 5, 1), ["2-2"],
            new AssignmentSettings(1, null, [new Region(RegionKind.Name, 0, new NormalizedRect(0.6, 0.1, 0.3, 0.05))]), "과제");
        _assignments.Create(_a, _roster.Load(T).Select(e => e.StudentId).ToList());
        var src = Path.Combine(_dir, "src");
        TestFiles.Jpg(Path.Combine(src, "a.jpg"));
        TestFiles.Jpg(Path.Combine(src, "b.jpg"));
        new ScanImporter(_assignments).Import(_a, AssignmentFolders.For(Path.Combine(_dir, "work"), _a), [src]);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private LinkingViewModel Vm(ISubmissionReader reader) => new(_assignments, _roster, _links, () => reader) { Assignment = _a };

    private static FakeReader Reader() => new(new()
    {
        [1] = new IdFieldReading("2201", null, null, null, "가상하나"),
        [2] = new IdFieldReading(null, null, null, null, null),
    });

    [Fact]
    public void Loads_submissions_before_recognition()
    {
        var vm = Vm(Reader());
        Assert.Equal(2, vm.Rows.Count);
        Assert.All(vm.Rows, r => Assert.Null(r.Status));
    }

    [Fact]
    public async Task Recognize_all_links_and_counts()
    {
        var vm = Vm(Reader());

        await vm.RecognizeAllCommand.ExecuteAsync(null);

        Assert.Equal(LinkStatus.Auto, vm.Rows[0].Status);
        Assert.Equal("2201", vm.Rows[0].Linked?.StudentNumber);
        Assert.Equal(LinkStatus.NeedsReview, vm.Rows[1].Status);
        Assert.Equal(new LinkStats(2, 1, 1, 0, 0, 0, 0), vm.Stats);
        Assert.Contains("자동 1", vm.StatsText);
    }

    [Fact]
    public void Search_matches_student_number_prefix_and_name()
    {
        var targets = _roster.Load(T);

        Assert.Equal(["2201", "2202"], LinkingViewModel.Search(targets, "22").Select(e => e.StudentNumber));
        Assert.Equal(["2202"], LinkingViewModel.Search(targets, "2202").Select(e => e.StudentNumber));
        Assert.Equal(["2202"], LinkingViewModel.Search(targets, "두리").Select(e => e.StudentNumber));
        Assert.Empty(LinkingViewModel.Search(targets, "없음"));
    }

    [Fact]
    public async Task Typing_then_enter_confirms_top_match_and_moves_on()
    {
        var vm = Vm(Reader());
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        vm.SelectedRow = vm.Rows[1];

        vm.SearchText = "두리";
        Assert.Equal(["2202"], vm.SearchResults.Select(e => e.StudentNumber));
        vm.ConfirmTopSearchCommand.Execute(null);

        Assert.Equal(LinkStatus.Confirmed, vm.Rows[1].Status);
        Assert.Equal("2202", vm.Rows[1].Linked?.StudentNumber);
        Assert.Equal("", vm.SearchText);
    }

    [Fact]
    public async Task Choose_sets_choice_without_confirming()
    {
        var vm = Vm(Reader());
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        vm.SelectedRow = vm.Rows[1];
        vm.SearchText = "2202";

        vm.ChooseCommand.Execute(vm.SearchResults[0]);

        Assert.Equal("2202", vm.SelectedRow!.Choice?.StudentNumber);
        Assert.Equal(LinkStatus.NeedsReview, vm.Rows[1].Status);
    }

    [Fact]
    public async Task Confirm_saves_and_updates_stats()
    {
        var vm = Vm(Reader());
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        var row = vm.Rows[1];

        row.Choice = row.ChoiceOptions.Single(e => e.StudentNumber == "2202");
        vm.ConfirmCommand.Execute(row);

        Assert.Equal(LinkStatus.Confirmed, vm.Rows[1].Status);
        Assert.Equal(1, vm.Stats.Confirmed);
        Assert.Equal(1, vm.Stats.ManualDecisions);
        Assert.Equal(LinkStatus.Confirmed, _links.List(_a.Id).Single(l => l.StudentId is not null && l.Status == LinkStatus.Confirmed).Status);
    }

    [Fact]
    public async Task Confirming_a_different_student_counts_as_wrong_auto_link()
    {
        var vm = Vm(Reader());
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        var row = vm.Rows[0];

        row.Choice = row.ChoiceOptions.Single(e => e.StudentNumber == "2202");
        vm.ConfirmCommand.Execute(row);

        Assert.Equal(1, vm.Stats.AutoChangedByTeacher);
    }

    [Fact]
    public async Task Rerun_skips_teacher_decisions()
    {
        var reader = Reader();
        var vm = Vm(reader);
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        vm.MarkUnresolvedCommand.Execute(vm.Rows[1]);

        await vm.RecognizeAllCommand.ExecuteAsync(null);

        Assert.Equal(3, reader.Calls);
        Assert.Equal(LinkStatus.Unresolved, vm.Rows[1].Status);
    }

    [Fact]
    public async Task Reading_conflicts_block_auto_link()
    {
        var reader = Reader();
        reader.Conflicts[1] = ["학번 칸끼리 값이 다릅니다: 2201, 2202"];
        var vm = Vm(reader);

        await vm.RecognizeAllCommand.ExecuteAsync(null);

        Assert.Equal(LinkStatus.NeedsReview, vm.Rows[0].Status);
        Assert.Contains("학번 칸끼리", vm.Rows[0].Note);
    }

    [Fact]
    public async Task Teacher_decision_during_recognition_is_kept()
    {
        var reader = Reader();
        var vm = Vm(reader);
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        var first = vm.Rows[0].FirstPage.Id;
        var other = _roster.Load(T).Single(e => e.StudentNumber == "2202").StudentId;
        // 다시 읽는 도중 다른 창에서 교사가 첫 제출 건을 2202로 확정
        reader.OnRead = page => { if (page.Id == first) _links.Confirm(_a.Id, first, other); };

        await vm.RecognizeAllCommand.ExecuteAsync(null);

        var link = _links.List(_a.Id).Single(l => l.FirstPageId == first);
        Assert.Equal((LinkStatus.Confirmed, other), (link.Status, link.StudentId!.Value));
    }

    [Fact]
    public void Confirming_unread_row_then_reload_does_not_crash()
    {
        var vm = Vm(Reader());
        var row = vm.Rows[0];
        row.Choice = row.ChoiceOptions.First();

        vm.ConfirmCommand.Execute(row);

        Assert.Equal(LinkStatus.Confirmed, vm.Rows[0].Status);
        vm.Refresh();
        Assert.Equal(LinkStatus.Confirmed, vm.Rows[0].Status);
    }

    [Fact]
    public async Task Bad_image_marks_only_that_submission()
    {
        var reader = Reader();
        reader.Broken.Add(2);
        var vm = Vm(reader);

        await vm.RecognizeAllCommand.ExecuteAsync(null);

        Assert.Equal(LinkStatus.Auto, vm.Rows[0].Status);
        Assert.Equal(LinkStatus.NeedsReview, vm.Rows[1].Status);
        Assert.Contains("읽지 못", vm.Rows[1].Note);
    }

    [Fact]
    public async Task Incomplete_two_page_group_needs_review_and_stays_in_filter()
    {
        var b = new Assignment(Guid.NewGuid(), T, "두 쪽 과제", new DateOnly(2026, 5, 1), ["2-2"],
            new AssignmentSettings(2, null, [new Region(RegionKind.Name, 0, new NormalizedRect(0.6, 0.1, 0.3, 0.05))]), "두 쪽 과제");
        _assignments.Create(b, _roster.Load(T).Select(e => e.StudentId).ToList());
        var src = Path.Combine(_dir, "src2");
        foreach (var n in new[] { "1.jpg", "2.jpg", "3.jpg" }) TestFiles.Jpg(Path.Combine(src, n));
        new ScanImporter(_assignments).Import(b, AssignmentFolders.For(Path.Combine(_dir, "work"), b), [src]);
        var reader = new FakeReader(new()
        {
            [1] = new IdFieldReading("2201", null, null, null, "가상하나"),
            [3] = new IdFieldReading("2202", null, null, null, "가상두리"),
        });
        var vm = new LinkingViewModel(_assignments, _roster, _links, () => reader) { Assignment = b };

        await vm.RecognizeAllCommand.ExecuteAsync(null);

        Assert.Equal(LinkStatus.Auto, vm.Rows[0].Status);
        Assert.Equal(LinkStatus.NeedsReview, vm.Rows[1].Status);
        vm.ShowOnlyNeedsReview = true;
        Assert.Equal(2, Assert.Single(vm.Rows).Index);
    }

    [Fact]
    public async Task Missing_model_shows_problem()
    {
        var vm = new LinkingViewModel(_assignments, _roster, _links, () => throw new FileNotFoundException("모델 없음")) { Assignment = _a };

        await vm.RecognizeAllCommand.ExecuteAsync(null);

        Assert.NotNull(vm.Problem);
        Assert.All(vm.Rows, r => Assert.Null(r.Status));
    }

    [Fact]
    public async Task Show_only_needs_review_filters()
    {
        var vm = Vm(Reader());
        await vm.RecognizeAllCommand.ExecuteAsync(null);

        vm.ShowOnlyNeedsReview = true;

        Assert.Equal(LinkStatus.NeedsReview, Assert.Single(vm.Rows).Status);
    }

    [Fact]
    public async Task Choice_options_put_candidates_first()
    {
        var vm = Vm(new FakeReader(new() { [2] = new IdFieldReading(null, null, null, null, "가상두리") }));
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        Assert.Equal("2202", vm.Rows[1].ChoiceOptions[0].StudentNumber);
        Assert.Equal(2, vm.Rows[1].ChoiceOptions.Count);
    }

    [Fact]
    public async Task Swapping_two_confirmed_students_goes_through_correction_batch()
    {
        var vm = Vm(Reader());
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        var hana = _roster.Load(T).Single(e => e.StudentNumber == "2201");
        var duri = _roster.Load(T).Single(e => e.StudentNumber == "2202");
        vm.Rows[0].Choice = hana; vm.ConfirmCommand.Execute(vm.Rows[0]);
        vm.Rows[1].Choice = duri; vm.ConfirmCommand.Execute(vm.Rows[1]);
        Assert.Empty(vm.Corrections);

        // 첫 건을 두리로 바꾸면 두리의 건도 정정 목록에 들어온다.
        vm.Rows[0].Choice = duri;
        vm.ConfirmCommand.Execute(vm.Rows[0]);
        Assert.Equal(2, vm.Corrections.Count);
        Assert.False(vm.ApplyCorrectionsCommand.CanExecute(null));
        Assert.Equal(hana.StudentId, _links.List(_a.Id).Single(l => l.FirstPageId == vm.Rows[0].FirstPage.Id).StudentId); // 아직 그대로

        vm.Corrections.Single(c => c.PulledIn).Decision = vm.Corrections.Single(c => c.PulledIn).Options.Single(o => o.StudentNumber == "2201");
        Assert.True(vm.ApplyCorrectionsCommand.CanExecute(null));
        vm.ApplyCorrectionsCommand.Execute(null);

        var links = _links.List(_a.Id).ToDictionary(l => l.FirstPageId, l => l.StudentId);
        Assert.Equal(duri.StudentId, links[vm.Rows[0].FirstPage.Id]);
        Assert.Equal(hana.StudentId, links[vm.Rows[1].FirstPage.Id]);
        Assert.Empty(vm.Corrections);
    }

    [Fact]
    public async Task Correction_can_leave_pulled_in_submission_unsorted()
    {
        var vm = Vm(Reader());
        await vm.RecognizeAllCommand.ExecuteAsync(null);
        var hana = _roster.Load(T).Single(e => e.StudentNumber == "2201");
        vm.Rows[0].Choice = hana; vm.ConfirmCommand.Execute(vm.Rows[0]);
        vm.Rows[1].Choice = hana; vm.ConfirmCommand.Execute(vm.Rows[1]); // 하나에게 이미 연결됨 → 정정 목록
        Assert.Equal(2, vm.Corrections.Count);
        vm.Corrections.Single(c => c.PulledIn).Unresolved = true;
        vm.ApplyCorrectionsCommand.Execute(null);
        Assert.Equal(LinkStatus.Unresolved, _links.List(_a.Id).Single(l => l.FirstPageId == vm.Rows[0].FirstPage.Id).Status);
        Assert.Equal(hana.StudentId, _links.List(_a.Id).Single(l => l.FirstPageId == vm.Rows[1].FirstPage.Id).StudentId);
    }

    [Fact]
    public async Task Student_deleted_during_recognition_is_not_linked()
    {
        var reader = Reader();
        var vm = Vm(reader);
        var gone = _roster.Load(T).Single(e => e.StudentNumber == "2201");
        // 읽는 도중 명단 화면에서 2201을 지운다
        reader.OnRead = _ =>
        {
            reader.OnRead = null;
            _roster.DeleteEntry(gone);
        };

        await vm.RecognizeAllCommand.ExecuteAsync(null);

        Assert.DoesNotContain(_links.List(_a.Id), l => l.StudentId == gone.StudentId || l.AutoStudentId == gone.StudentId);
        Assert.Equal(LinkStatus.NeedsReview, vm.Rows[0].Status);
    }
}
