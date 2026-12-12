using Songeul.App.Services;
using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.Tests;

public sealed class AssignmentsViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-avm-{Guid.NewGuid():N}");
    private readonly AssignmentRepository _assignments;
    private readonly RosterRepository _roster;
    private readonly AssignmentsViewModel _vm;
    private readonly FakeDialogs _dialogs = new();
    private static readonly Term T = new(2026, 1);

    public AssignmentsViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        _roster = new RosterRepository(db);
        _roster.AddTerm(T);
        IncomingRosterRow Row(string sn, string label) => new(new ValidRosterRow(2, sn, "가상" + sn, null, null, null, label, false), label);
        _roster.Apply(T, RosterDiff.Compute([], [Row("2201", "2-2"), Row("2202", "2-2"), Row("2601", "2-6"), Row("2101", "2-1")]), RosterApplyOptions.None);
        _assignments = new AssignmentRepository(db);
        _vm = new AssignmentsViewModel(_assignments, _roster, _dialogs, Path.Combine(_dir, "work")) { Term = T };
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void FillNew(string name, params string[] classes)
    {
        _vm.NewCommand.Execute(null);
        _vm.Name = name;
        _vm.AssignedOn = new DateTime(2026, 5, 10);
        foreach (var c in _vm.Classes) c.Selected = classes.Contains(c.Label);
    }

    [Fact]
    public void Classes_come_from_term_roster()
        => Assert.Equal(["2-1", "2-2", "2-6"], _vm.Classes.Select(c => c.Label));

    [Fact]
    public void Refresh_classes_picks_up_roster_changes_and_keeps_selection()
    {
        _vm.Classes.Single(c => c.Label == "2-2").Selected = true;
        _roster.Apply(T, RosterDiff.Compute(_roster.Load(T),
            [.. _roster.Load(T).Select(e => new IncomingRosterRow(new ValidRosterRow(2, e.StudentNumber, e.Name, null, null, null, e.ClassLabel, false), e.ClassLabel)),
             new IncomingRosterRow(new ValidRosterRow(2, "2901", "가상", null, null, null, "2-9", false), "2-9")]),
            RosterApplyOptions.None);

        _vm.RefreshClasses();

        Assert.Contains(_vm.Classes, c => c.Label == "2-9");
        Assert.True(_vm.Classes.Single(c => c.Label == "2-2").Selected);
    }

    [Fact]
    public void Save_new_assignment_stores_targets_and_creates_folders()
    {
        FillNew("IV-1-3", "2-2", "2-6");
        _vm.PagesPerSubmission = 2;
        _vm.FixedGrade = 2;
        _vm.AddRegion(RegionKind.StudentNumber, 0, new NormalizedRect(0.7, 0.1, 0.2, 0.05));

        _vm.SaveCommand.Execute(null);

        Assert.Null(_vm.Problem);
        var saved = Assert.Single(_assignments.List(T));
        Assert.Equal(["2-2", "2-6"], saved.ClassLabels);
        Assert.Equal(2, saved.Settings.PagesPerSubmission);
        Assert.Equal(2, saved.Settings.FixedGrade);
        Assert.Single(saved.Settings.Regions);
        Assert.Equal(3, _assignments.Targets(saved.Id).Count);
        Assert.True(Directory.Exists(AssignmentFolders.For(Path.Combine(_dir, "work"), saved).Pending));
        Assert.Equal(saved.Id, _vm.Selected?.Id);
    }

    [Fact]
    public void Names_mapping_to_same_folder_are_problem()
    {
        FillNew("과제:1", "2-2");
        _vm.SaveCommand.Execute(null);
        FillNew("과제?1", "2-2");

        _vm.SaveCommand.Execute(null);

        Assert.NotNull(_vm.Problem);
        Assert.Single(_assignments.List(T));
    }

    [Fact]
    public void Rename_keeps_work_folder()
    {
        FillNew("IV-1-3", "2-2");
        _vm.SaveCommand.Execute(null);
        var before = AssignmentFolders.For(Path.Combine(_dir, "work"), _vm.Selected!).Pending;

        _vm.Name = "IV-1-3 원소";
        _vm.SaveCommand.Execute(null);

        Assert.Equal(before, AssignmentFolders.For(Path.Combine(_dir, "work"), _vm.Selected!).Pending);
    }

    [Fact]
    public void Backdated_assignment_uses_enrollment_history()
    {
        var id = _roster.Load(T).Single(e => e.StudentNumber == "2202").StudentId;
        // 5/21 전출 → 5/23 재전입
        _roster.Apply(T, RosterDiff.Compute(_roster.Load(T), [.. _roster.Load(T).Where(e => e.StudentNumber != "2202").Select(Keep)]),
            new RosterApplyOptions(new HashSet<Guid> { id }, new DateOnly(2026, 5, 21), null));
        _roster.Apply(T, RosterDiff.Compute(_roster.Load(T), [.. _roster.Load(T).Select(Keep)]),
            RosterApplyOptions.None with { EnrollOn = new DateOnly(2026, 5, 23) });

        FillNew("지난 과제", "2-2");
        _vm.AssignedOn = new DateTime(2026, 5, 20);
        _vm.SaveCommand.Execute(null);

        Assert.Contains(id, _assignments.Targets(_vm.Selected!.Id));
    }

    private static IncomingRosterRow Keep(RosterEntry e)
        => new(new ValidRosterRow(2, e.StudentNumber, e.Name, e.Grade, e.ClassNo, e.Number, e.ClassLabel, false), e.ClassLabel);

    [Fact]
    public void Unusable_work_root_is_problem_and_saves_nothing()
    {
        var blocked = Path.Combine(_dir, "blocked");
        File.WriteAllText(blocked, "파일");
        var vm = new AssignmentsViewModel(_assignments, _roster, new FakeDialogs(), blocked) { Term = T };
        vm.NewCommand.Execute(null);
        vm.Name = "과제";
        vm.Classes.First().Selected = true;

        vm.SaveCommand.Execute(null);

        Assert.NotNull(vm.Problem);
        Assert.Empty(_assignments.List(T));
    }

    [Fact]
    public void Non_image_reference_is_rejected()
    {
        var fake = Path.Combine(_dir, "가짜.jpg");
        File.WriteAllText(fake, "not an image");
        var vm = new AssignmentsViewModel(_assignments, _roster, new FakeDialogs { OpenPath = fake }, Path.Combine(_dir, "work")) { Term = T };

        vm.PickReferenceImageCommand.Execute(null);

        Assert.Null(vm.ReferenceImagePath);
        Assert.NotNull(vm.StatusMessage);
    }

    [Fact]
    public void Duplicate_name_in_term_is_problem()
    {
        FillNew("IV-1-3", "2-2");
        _vm.SaveCommand.Execute(null);
        FillNew("IV-1-3", "2-6");

        _vm.SaveCommand.Execute(null);

        Assert.NotNull(_vm.Problem);
        Assert.Single(_assignments.List(T));
    }

    [Fact]
    public void Missing_name_or_class_is_problem()
    {
        FillNew("", "2-2");
        _vm.SaveCommand.Execute(null);
        Assert.NotNull(_vm.Problem);

        FillNew("IV-1-3");
        _vm.SaveCommand.Execute(null);
        Assert.NotNull(_vm.Problem);
        Assert.Empty(_assignments.List(T));
    }

    [Fact]
    public void Region_beyond_pages_per_submission_is_problem()
    {
        FillNew("IV-1-3", "2-2");
        _vm.AddRegion(RegionKind.Name, 1, new NormalizedRect(0.1, 0.1, 0.1, 0.1));
        _vm.SaveCommand.Execute(null);
        Assert.NotNull(_vm.Problem);
    }

    [Fact]
    public void Selecting_assignment_loads_edit_state_and_updates()
    {
        FillNew("IV-1-3", "2-2");
        _vm.SaveCommand.Execute(null);
        _vm.NewCommand.Execute(null);

        _vm.Selected = _vm.Assignments[0];
        Assert.Equal("IV-1-3", _vm.Name);
        Assert.True(_vm.Classes.Single(c => c.Label == "2-2").Selected);

        _vm.Name = "IV-1-3 수정";
        _vm.SaveCommand.Execute(null);
        Assert.Equal("IV-1-3 수정", Assert.Single(_assignments.List(T)).Name);
    }

    [Fact]
    public void Questions_are_saved_reloaded_and_copied()
    {
        FillNew("문항 과제", "2-2");
        _vm.AddQuestionCommand.Execute(null);
        _vm.AddQuestionCommand.Execute(null);
        _vm.Questions[1].Rule = " 숫자만 ";
        _vm.SaveCommand.Execute(null);
        Assert.Null(_vm.Problem);

        var stored = _assignments.Get(_vm.Selected!.Id)!;
        Assert.Equal([new QuestionSpec("1번", null), new QuestionSpec("2번", "숫자만")], stored.Settings.Questions);

        _vm.NewCommand.Execute(null);
        Assert.Empty(_vm.Questions);
        _vm.CopyFromCommand.Execute(stored);
        Assert.Equal(["1번", "2번"], _vm.Questions.Select(q => q.Label));
        _vm.RemoveQuestionCommand.Execute(_vm.Questions[0]);
        Assert.Single(_vm.Questions);
    }

    [Fact]
    public void Blank_or_duplicate_question_is_problem()
    {
        FillNew("문항 과제", "2-2");
        _vm.AddQuestionCommand.Execute(null);
        _vm.Questions[0].Label = " ";
        _vm.SaveCommand.Execute(null);
        Assert.Equal("문항 이름을 입력하세요.", _vm.Problem);
        _vm.Questions[0].Label = "1";
        _vm.AddQuestionCommand.Execute(null);
        _vm.Questions[1].Label = "1";
        _vm.SaveCommand.Execute(null);
        Assert.Equal("같은 이름의 문항이 있습니다.", _vm.Problem);
    }

    /// <summary>3쪽 이상 과제: 쪽수를 고를 수 있고, 영역 화면의 쪽 선택·저장 전 확인이 그 쪽수만큼 나온다.</summary>
    [Fact]
    public void Four_page_assignment_offers_and_saves_four_pages()
    {
        Assert.Equal(Enumerable.Range(1, AssignmentSettings.MaxPagesPerSubmission), _vm.PagesOptions);
        FillNew("소책자", "2-2");
        _vm.PagesPerSubmission = 4;
        Assert.Equal([1, 2, 3, 4], _vm.PageChoices);
        _vm.AddRegion(RegionKind.Privacy, 3, new NormalizedRect(0.1, 0.1, 0.3, 0.1));
        _vm.SaveCommand.Execute(null);

        Assert.Null(_vm.Problem);
        var saved = Assert.Single(_assignments.List(T));
        Assert.Equal(4, saved.Settings.PagesPerSubmission);
        Assert.Equal(3, Assert.Single(saved.Settings.Regions).PageIndex);
        Assert.Equal([1, 2, 3, 4], _vm.PageChoices);

        _vm.CurrentPageIndex = 3;
        _vm.AddQuestionFromPixels(10, 500, 900, 200, 1000, 1000);
        Assert.Equal(3, _vm.Questions.Single().Area!.PageIndex);
        _vm.SaveRegionsCommand.Execute(null);
        Assert.Null(_vm.Problem);
        Assert.Equal(3, _assignments.List(T).Single().Settings.Questions.Single().Area!.PageIndex);
    }

    [Fact]
    public void Copy_from_copies_settings_not_targets()
    {
        FillNew("IV-1-3", "2-2");
        _vm.PagesPerSubmission = 2;
        _vm.AddRegion(RegionKind.Name, 1, new NormalizedRect(0.1, 0.1, 0.1, 0.1));
        _vm.SaveCommand.Execute(null);
        var source = _vm.Selected!;

        _vm.CopyFromCommand.Execute(source);

        Assert.Null(_vm.Selected);
        Assert.Equal("IV-1-3 복사", _vm.Name);
        Assert.Equal(2, _vm.PagesPerSubmission);
        Assert.Single(_vm.Regions);
        Assert.True(_vm.Classes.Single(c => c.Label == "2-2").Selected);
        // 대상 학생은 복사하지 않고 학급·배정일로 다시 정한다.
        Assert.Equal(2, _vm.Targets.Count(t => t.Included));
    }

    [Fact]
    public void Excluding_target_is_saved()
    {
        FillNew("IV-1-3", "2-2");
        _vm.SaveCommand.Execute(null);
        Assert.Equal(2, _vm.Targets.Count(t => t.Included));

        _vm.Targets.First().Included = false;
        _vm.SaveCommand.Execute(null);

        Assert.Single(_assignments.Targets(_vm.Selected!.Id));
    }

    [Fact]
    public void Checking_classes_lists_their_students_before_saving()
    {
        FillNew("새 과제", "2-2");
        Assert.Equal(["2201", "2202"], _vm.Targets.Select(t => t.Entry.StudentNumber));
        Assert.All(_vm.Targets, t => Assert.True(t.Included));

        _vm.Targets[0].Included = false;
        _vm.Classes.Single(c => c.Label == "2-6").Selected = true;

        Assert.Equal(["2201", "2202", "2601"], _vm.Targets.Select(t => t.Entry.StudentNumber));
        Assert.False(_vm.Targets[0].Included);   // 앞서 뺀 학생은 그대로
        Assert.Equal(2, _vm.IncludedCount);

        _vm.SaveCommand.Execute(null);
        Assert.Equal(2, _assignments.Targets(_vm.Selected!.Id).Count);
    }

    [Fact]
    public void Exclude_all_and_include_all_targets()
    {
        FillNew("새 과제", "2-2", "2-6");
        _vm.ExcludeAllTargetsCommand.Execute(null);
        Assert.Equal(0, _vm.IncludedCount);

        _vm.SaveCommand.Execute(null);
        Assert.NotNull(_vm.Problem);
        Assert.Empty(_assignments.List(T));

        _vm.IncludeAllTargetsCommand.Execute(null);
        Assert.Equal(3, _vm.IncludedCount);
    }

    [Fact]
    public void Unchecking_a_class_on_saved_assignment_drops_its_students()
    {
        FillNew("IV-1-3", "2-2", "2-6");
        _vm.SaveCommand.Execute(null);

        _vm.Classes.Single(c => c.Label == "2-6").Selected = false;
        _vm.SaveCommand.Execute(null);

        Assert.Equal(2, _assignments.Targets(_vm.Selected!.Id).Count);
        Assert.Equal(["2-2"], _vm.Selected!.ClassLabels);
    }

    [Fact]
    public void Delete_asks_then_recycles_only_files_the_app_made()
    {
        var dialogs = new FakeDialogs { ConfirmAnswer = false };
        var vm = new AssignmentsViewModel(_assignments, _roster, dialogs, Path.Combine(_dir, "work")) { Term = T };
        vm.NewCommand.Execute(null);
        vm.Name = "지울 과제";
        vm.Classes.Single(c => c.Label == "2-2").Selected = true;
        vm.SaveCommand.Execute(null);
        var a = vm.Selected!;
        var paths = AssignmentFolders.For(Path.Combine(_dir, "work"), a);
        // 교사가 처리전 폴더에 직접 넣은 원본을 그 자리에서 가져온 경우
        var original = Path.Combine(paths.Pending, "원본.jpg");
        Infrastructure.Tests.Scans.TestFiles.Jpg(original);
        new Infrastructure.Scans.ScanImporter(_assignments).Import(a, paths, [original]);
        var copy = _assignments.Pages(a.Id).Single().WorkingPath;
        Assert.NotEqual(original, copy);

        vm.DeleteCommand.Execute(null);
        Assert.Single(_assignments.List(T));   // 아니요
        Assert.Single(dialogs.Confirmations);

        dialogs.ConfirmAnswer = true;
        vm.DeleteCommand.Execute(null);

        Assert.Empty(_assignments.List(T));
        Assert.Empty(vm.Assignments);
        Assert.Null(vm.Selected);
        Assert.Equal([copy], dialogs.Recycled);
        Assert.True(File.Exists(original));          // 원본은 남는다
        Assert.False(Directory.Exists(paths.Done));  // 빈 폴더만 치운다
        Assert.True(Directory.Exists(paths.Pending));
        Assert.False(vm.DeleteCommand.CanExecute(null));
    }

    [Fact]
    public void Delete_is_blocked_while_another_screen_works_on_the_assignment()
    {
        FillNew("작업 중 과제", "2-2");
        _vm.SaveCommand.Execute(null);
        _vm.BusyReason = _ => "작업 중";

        _vm.DeleteCommand.Execute(null);

        Assert.Equal("작업 중", _vm.Problem);
        Assert.Single(_assignments.List(T));
    }

    [Fact]
    public void Saved_target_who_moved_class_stays_when_classes_change()
    {
        FillNew("IV-1-3", "2-2");
        _vm.SaveCommand.Execute(null);
        var moved = _roster.Load(T).Single(e => e.StudentNumber == "2201");
        // 2201이 2-1로 반을 옮겼다
        _roster.Apply(T, RosterDiff.Compute(_roster.Load(T),
            [.. _roster.Load(T).Select(e => new IncomingRosterRow(new ValidRosterRow(2, e.StudentNumber, e.Name, null, null, null, e.StudentNumber == "2201" ? "2-1" : e.ClassLabel, false),
                e.StudentNumber == "2201" ? "2-1" : e.ClassLabel))]), RosterApplyOptions.None);
        _vm.RefreshClasses();
        _vm.Selected = null;
        _vm.Selected = _assignments.List(T).Single();
        Assert.Contains(_vm.Targets, t => t.Entry.StudentId == moved.StudentId && t.Included);

        _vm.Classes.Single(c => c.Label == "2-6").Selected = true;
        _vm.SaveCommand.Execute(null);

        Assert.Contains(moved.StudentId, _assignments.Targets(_vm.Selected!.Id));
    }

    [Theory]
    [InlineData(10, 20, 50, 40, 0.1, 0.1, 0.5, 0.2)]
    [InlineData(60, 60, -50, -40, 0.1, 0.1, 0.5, 0.2)]   // 거꾸로 드래그
    [InlineData(-10, 190, 50, 40, 0, 0.95, 0.4, 0.05)]   // 이미지 밖은 잘라냄
    public void To_normalized_clamps_to_image(double x, double y, double w, double h, double ex, double ey, double ew, double eh)
    {
        var r = RegionGeometry.ToNormalized(x, y, w, h, 100, 200)!;
        Assert.Equal(ex, r.X, 6);
        Assert.Equal(ey, r.Y, 6);
        Assert.Equal(ew, r.Width, 6);
        Assert.Equal(eh, r.Height, 6);
    }

    [Fact]
    public void To_normalized_returns_null_for_empty_drag()
        => Assert.Null(RegionGeometry.ToNormalized(10, 10, 0, 5, 100, 200));

    /// <summary>저장한 2쪽 과제에 스캔 jpg를 count장 가져온다.</summary>
    private Assignment SavedWithScans(int pages, int count)
    {
        FillNew("영역 과제", "2-2");
        _vm.PagesPerSubmission = pages;
        _vm.SaveCommand.Execute(null);
        var a = _vm.Selected!;
        var sources = Enumerable.Range(1, count).Select(i =>
        {
            var path = Path.Combine(_dir, "src", $"p{i:00}.jpg");
            Infrastructure.Tests.Scans.TestFiles.Jpg(path, (byte)i);
            return path;
        }).ToList();
        new Infrastructure.Scans.ScanImporter(_assignments).Import(a, AssignmentFolders.For(Path.Combine(_dir, "work"), a), sources);
        _vm.RefreshScans();
        return a;
    }

    [Fact]
    public void Imported_scans_become_reference_pages_for_drawing()
    {
        SavedWithScans(pages: 2, count: 4);

        Assert.Equal(2, _vm.ScanSubmissions.Count);
        Assert.Equal(1, _vm.ReferenceSubmission?.Index);
        Assert.Equal(_vm.ScanSubmissions[0].Pages[0].WorkingPath, _vm.ReferenceImagePath);
        Assert.False(_vm.PreviousReferenceCommand.CanExecute(null));

        _vm.CurrentPageIndex = 1;
        Assert.Equal(_vm.ScanSubmissions[0].Pages[1].WorkingPath, _vm.ReferenceImagePath);

        _vm.NextReferenceCommand.Execute(null);
        Assert.Equal(2, _vm.ReferenceSubmission?.Index);
        Assert.Equal(_vm.ScanSubmissions[1].Pages[1].WorkingPath, _vm.ReferenceImagePath);
        Assert.False(_vm.NextReferenceCommand.CanExecute(null));
        Assert.True(_vm.PreviousReferenceCommand.CanExecute(null));
    }

    [Fact]
    public void Overlay_check_lists_every_submission_on_the_current_page_and_opens_one_as_reference()
    {
        SavedWithScans(pages: 1, count: 6);

        Assert.Equal([4, 2], _vm.OverlayRows.Select(r => r.Count));
        Assert.Equal(_vm.ScanSubmissions.Select(x => x.Pages[0].WorkingPath), _vm.OverlayRows.SelectMany(r => r).Select(i => i.ImagePath));

        var fifth = _vm.OverlayRows[1][0];
        _vm.UseAsReferenceCommand.Execute(fifth);

        Assert.Equal(5, _vm.ReferenceSubmission?.Index);
        Assert.Equal(fifth.ImagePath, _vm.ReferenceImagePath);
    }

    [Fact]
    public void Refresh_keeps_the_reference_submission_and_switching_assignment_starts_over()
    {
        SavedWithScans(pages: 1, count: 3);
        _vm.NextReferenceCommand.Execute(null);
        _vm.NextReferenceCommand.Execute(null);

        _vm.RefreshScans();
        Assert.Equal(3, _vm.ReferenceSubmission?.Index);

        _vm.NewCommand.Execute(null);
        Assert.Empty(_vm.ScanSubmissions);
        Assert.Null(_vm.ReferenceSubmission);
        Assert.Null(_vm.ReferenceImagePath);
    }

    [Fact]
    public void Saving_regions_needs_a_saved_assignment_and_stores_drawn_regions()
    {
        FillNew("영역 저장", "2-2");
        Assert.False(_vm.SaveRegionsCommand.CanExecute(null));
        _vm.SaveCommand.Execute(null);
        Assert.True(_vm.SaveRegionsCommand.CanExecute(null));
        Assert.False(_vm.HasPrivacyRegion);

        _vm.AddRegion(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.05, 0.3, 0.1));
        Assert.True(_vm.HasPrivacyRegion);
        Assert.True(_vm.HasUnsavedRegions);
        _vm.SaveRegionsCommand.Execute(null);

        Assert.Null(_vm.Problem);
        Assert.False(_vm.HasUnsavedRegions);
        _vm.AddQuestionCommand.Execute(null);
        Assert.True(_vm.HasUnsavedRegions);
        _vm.SaveRegionsCommand.Execute(null);
        _vm.Questions[0].Label = "고친 문항";
        Assert.True(_vm.HasUnsavedRegions);
        Assert.Single(_assignments.List(T).Single().Settings.Regions);
    }

    [Fact]
    public void Saving_regions_uses_the_saved_page_count_and_leaves_basic_drafts_alone()
    {
        var a = SavedWithScans(pages: 1, count: 2);
        _vm.PagesPerSubmission = 2;   // 저장하지 않은 2단계 입력
        _vm.Name = "이름 고치는 중";

        _vm.AddRegion(RegionKind.Name, 1, new NormalizedRect(0.1, 0.1, 0.1, 0.1));
        _vm.SaveRegionsCommand.Execute(null);
        Assert.Contains("1쪽", _vm.Problem);   // 스캔은 저장한 1쪽 기준으로 묶여 있다

        _vm.RemoveRegionCommand.Execute(_vm.Regions.Single());
        _vm.AddRegion(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.05, 0.3, 0.1));
        _vm.SaveRegionsCommand.Execute(null);

        Assert.Null(_vm.Problem);
        var stored = _assignments.Get(a.Id)!;
        Assert.Equal(1, stored.Settings.PagesPerSubmission);
        Assert.Equal("영역 과제", stored.Name);
        Assert.Single(stored.Settings.Regions);
        Assert.Equal("이름 고치는 중", _vm.Name);   // 2단계 입력은 그대로 남는다
        Assert.True(_vm.HasUnsavedBasics());
        Assert.False(_vm.HasUnsavedRegions);
    }

    [Fact]
    public void Saving_basics_keeps_saved_regions_and_ignores_region_drafts()
    {
        var a = SavedWithScans(pages: 1, count: 1);
        _vm.AddRegion(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.05, 0.3, 0.1));
        _vm.SaveRegionsCommand.Execute(null);
        _vm.AddRegion(RegionKind.Name, 0, new NormalizedRect(0.1, 0.1, 0.1, 0.1));   // 저장하지 않은 영역

        _vm.Name = "새 이름";
        _vm.SaveCommand.Execute(null);

        var stored = _assignments.Get(a.Id)!;
        Assert.Equal("새 이름", stored.Name);
        Assert.Equal([RegionKind.Privacy], stored.Settings.Regions.Select(r => r.Kind));
    }

    [Fact]
    public void Leaving_regions_asks_then_saves_discards_or_stays()
    {
        var a = SavedWithScans(pages: 1, count: 1);
        Assert.True(_vm.ConfirmLeaveRegions());
        Assert.Empty(_dialogs.DraftQuestions);   // 바뀐 것이 없으면 묻지 않는다

        _vm.AddRegion(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.05, 0.3, 0.1));
        _dialogs.DraftAnswer = DraftChoice.Stay;
        Assert.False(_vm.ConfirmLeaveRegions());
        Assert.True(_vm.HasUnsavedRegions);   // 머물면 그대로 둔다

        _dialogs.DraftAnswer = DraftChoice.Save;
        Assert.True(_vm.ConfirmLeaveRegions());
        Assert.Single(_assignments.Get(a.Id)!.Settings.Regions);

        _vm.AddRegion(RegionKind.Name, 0, new NormalizedRect(0.1, 0.1, 0.1, 0.1));
        _dialogs.DraftAnswer = DraftChoice.Discard;
        Assert.True(_vm.ConfirmLeaveRegions());
        Assert.Single(_vm.Regions);   // 버리고 저장한 값으로 되돌린다
        Assert.False(_vm.HasUnsavedRegions);
        Assert.Single(_assignments.Get(a.Id)!.Settings.Regions);
    }

    [Fact]
    public void Failed_region_save_keeps_the_teacher_on_the_screen()
    {
        SavedWithScans(pages: 1, count: 1);
        _vm.AddQuestionCommand.Execute(null);
        _vm.AddQuestionCommand.Execute(null);
        _vm.Questions[1].Label = _vm.Questions[0].Label;   // 같은 이름 → 저장 실패
        _dialogs.DraftAnswer = DraftChoice.Save;

        Assert.False(_vm.ConfirmLeaveRegions());
        Assert.Single(_dialogs.Notices);
        Assert.True(_vm.HasUnsavedRegions);
    }

    [Fact]
    public void Leaving_basics_asks_then_saves_reverts_or_stays()
    {
        FillNew("새 과제", "2-2");
        _dialogs.DraftAnswer = DraftChoice.Save;
        Assert.True(_vm.ConfirmLeaveBasics());
        Assert.Equal("새 과제", Assert.Single(_assignments.List(T)).Name);
        Assert.False(_vm.HasUnsavedBasics());

        _vm.Name = "고친 이름";
        _dialogs.DraftAnswer = DraftChoice.Stay;
        Assert.False(_vm.ConfirmLeaveBasics());
        Assert.Equal("고친 이름", _vm.Name);

        _dialogs.DraftAnswer = DraftChoice.Discard;
        Assert.True(_vm.ConfirmLeaveBasics());
        Assert.Equal("새 과제", _vm.Name);
        Assert.Equal("새 과제", Assert.Single(_assignments.List(T)).Name);
    }

    [Fact]
    public void Picking_another_assignment_with_drafts_asks_and_can_stay()
    {
        var first = SavedWithScans(pages: 1, count: 1);
        FillNew("둘째 과제", "2-2");
        _vm.SaveCommand.Execute(null);
        _vm.PickedAssignment = _vm.Assignments.Single(x => x.Id == first.Id);
        Assert.Empty(_dialogs.DraftQuestions);

        _vm.AddRegion(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.05, 0.3, 0.1));
        _dialogs.DraftAnswer = DraftChoice.Stay;
        _vm.PickedAssignment = _vm.Assignments.Single(x => x.Name == "둘째 과제");
        Assert.Equal(first.Id, _vm.Selected?.Id);   // 머물면 과제를 바꾸지 않는다
        Assert.True(_vm.HasUnsavedRegions);

        _dialogs.DraftAnswer = DraftChoice.Save;
        _vm.PickedAssignment = _vm.Assignments.Single(x => x.Name == "둘째 과제");
        Assert.Equal("둘째 과제", _vm.Selected?.Name);
        Assert.Single(_assignments.Get(first.Id)!.Settings.Regions);
    }

    [Fact]
    public void Saving_regions_keeps_the_reference_submission()
    {
        SavedWithScans(pages: 1, count: 3);
        _vm.NextReferenceCommand.Execute(null);
        _vm.NextReferenceCommand.Execute(null);
        _vm.AddRegion(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.05, 0.3, 0.1));

        _vm.SaveRegionsCommand.Execute(null);

        Assert.Equal(3, _vm.ReferenceSubmission?.Index);
    }

    [Fact]
    public void File_picked_reference_survives_refresh_until_a_submission_is_chosen()
    {
        SavedWithScans(pages: 1, count: 2);
        var png = Path.Combine(_dir, "기준.png");
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(4, 4, 96, 96, System.Windows.Media.PixelFormats.Gray8, null, new byte[16], 4);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var f = File.Create(png)) encoder.Save(f);
        _dialogs.OpenPath = png;

        _vm.PickReferenceImageCommand.Execute(null);
        Assert.Equal(png, _vm.ReferenceImagePath);
        _vm.RefreshScans();
        Assert.Equal(png, _vm.ReferenceImagePath);

        _vm.NextReferenceCommand.Execute(null);
        Assert.Equal(_vm.ScanSubmissions[1].Pages[0].WorkingPath, _vm.ReferenceImagePath);
    }

    [Fact]
    public void Overlay_rows_follow_the_column_count()
    {
        SavedWithScans(pages: 1, count: 7);
        _vm.OverlayColumns = 3;
        Assert.Equal([3, 3, 1], _vm.OverlayRows.Select(r => r.Count));
    }

    [Theory]
    [InlineData(DraftChoice.Save)]
    [InlineData(DraftChoice.Discard)]
    public void Picking_after_resolving_a_basic_draft_selects_the_refreshed_destination(DraftChoice answer)
    {
        FillNew("첫째", "2-2");
        _vm.SaveCommand.Execute(null);
        FillNew("둘째", "2-2");
        _vm.SaveCommand.Execute(null);
        var destination = _vm.Assignments.Single(x => x.Name == "첫째");
        _vm.Name = "둘째 고치는 중";
        _dialogs.DraftAnswer = answer;

        _vm.PickedAssignment = destination;

        Assert.Equal(destination.Id, _vm.Selected?.Id);
        Assert.Contains(_vm.Assignments, x => ReferenceEquals(x, _vm.Selected));   // 새로 채운 목록의 그 과제
        Assert.Equal("첫째", _vm.Name);
    }

    [Fact]
    public void Storage_failure_while_saving_keeps_the_draft_and_the_screen()
    {
        var a = SavedWithScans(pages: 1, count: 1);
        _vm.AddRegion(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.05, 0.3, 0.1));
        using (var c = new Database(Path.Combine(_dir, "app.db")).Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "CREATE TRIGGER fail_update BEFORE UPDATE ON assignments BEGIN SELECT RAISE(ABORT, '쓰기 실패'); END;";
            cmd.ExecuteNonQuery();
        }
        _dialogs.DraftAnswer = DraftChoice.Save;

        Assert.False(_vm.ConfirmLeaveRegions());
        Assert.Contains("저장하지 못했습니다", _vm.Problem);
        Assert.Single(_dialogs.Notices);
        Assert.True(_vm.HasUnsavedRegions);
        Assert.Empty(_assignments.Get(a.Id)!.Settings.Regions);
    }

    [Fact]
    public void Failed_target_write_leaves_the_saved_assignment_untouched()
    {
        FillNew("원래 이름", "2-2");
        _vm.SaveCommand.Execute(null);
        var id = _vm.Selected!.Id;
        using (var c = new Database(Path.Combine(_dir, "app.db")).Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "CREATE TRIGGER fail_targets BEFORE INSERT ON assignment_targets BEGIN SELECT RAISE(ABORT, 'write failed'); END;";
            cmd.ExecuteNonQuery();
        }
        _vm.Name = "바꾼 이름";

        _vm.SaveCommand.Execute(null);

        Assert.Contains("저장하지 못했습니다", _vm.Problem);
        Assert.True(_vm.StorageFailed);
        Assert.Equal("원래 이름", _assignments.Get(id)!.Name);   // 이름만 먼저 바뀌지 않는다
        Assert.Equal("바꾼 이름", _vm.Name);
        Assert.True(_vm.ConfirmCloseAnyway());
    }

    [Fact]
    public void Discard_during_a_database_outage_keeps_the_draft_and_selection()
    {
        FillNew("원래 이름", "2-2");
        _vm.SaveCommand.Execute(null);
        var saved = _vm.Selected;
        _vm.Name = "고치는 중";
        // DB 파일이 사라지면 읽기가 실패한다(빈 파일이 새로 생겨 표가 없다).
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(Path.Combine(_dir, "app.db"));
        _dialogs.DraftAnswer = DraftChoice.Discard;

        Assert.False(_vm.ConfirmLeaveBasics());

        Assert.True(_vm.StorageFailed);
        Assert.Single(_dialogs.Notices);
        Assert.Same(saved, _vm.Selected);
        Assert.Equal("고치는 중", _vm.Name);
    }

    private AssignmentsViewModel WithTitleReader(Func<string, NormalizedRect, string?> read)
        => new(_assignments, _roster, _dialogs, Path.Combine(_dir, "work"), read) { Term = T };

    [Fact]
    public async Task Dragging_a_question_area_adds_a_question_named_from_its_printed_title()
    {
        SavedWithScans(pages: 1, count: 1);
        var vm = WithTitleReader((_, _) => "탐구 질문");
        vm.PickedAssignment = vm.Assignments.Single();

        vm.AddQuestionFromPixels(50, 200, 900, 250, 1000, 1000);
        await vm.PendingTitleRead!;
        vm.AddQuestionFromPixels(50, 500, 900, 250, 1000, 1000);
        await vm.PendingTitleRead!;

        Assert.Equal(["탐구 질문", "탐구 질문 (2)"], vm.Questions.Select(q => q.Label));
        Assert.Equal(new QuestionArea(0, new NormalizedRect(0.05, 0.2, 0.9, 0.25)), vm.Questions[0].Area);
        Assert.True(vm.HasUnsavedRegions);

        // 스캔에서 읽은 제목은 외부 OCR에 함께 가므로 교사가 확인하기 전에는 저장하지 않는다.
        Assert.All(vm.Questions, q => Assert.True(q.TitleNeedsCheck));
        vm.SaveRegionsCommand.Execute(null);
        Assert.Contains("확인하세요", vm.Problem);
        Assert.Empty(_assignments.Get(vm.Selected!.Id)!.Settings.Questions);
        vm.Questions[0].ConfirmTitleCommand.Execute(null);
        vm.Questions[1].Label = vm.Questions[1].Label + " ";   // 공백만 바꿔서는 확인을 건너뛸 수 없다
        Assert.True(vm.Questions[1].TitleNeedsCheck);
        vm.SaveRegionsCommand.Execute(null);
        Assert.Contains("확인하세요", vm.Problem);
        vm.Questions[1].Label = "고친 제목";
        Assert.True(vm.Questions[1].TitleNeedsCheck);   // 고친 뒤에도 마지막 글을 확인해야 한다
        vm.Questions[1].ConfirmTitleCommand.Execute(null);
        Assert.False(vm.Questions[1].TitleNeedsCheck);
        vm.Questions[0].Label = "다시 고침";
        Assert.True(vm.Questions[0].TitleNeedsCheck);   // 확인한 뒤 고치면 다시 확인
        vm.Questions[0].ConfirmTitleCommand.Execute(null);

        vm.SaveRegionsCommand.Execute(null);
        Assert.Null(vm.Problem);
        Assert.Equal(vm.Questions[0].Area, _assignments.Get(vm.Selected!.Id)!.Settings.Questions[0].Area);
    }

    [Fact]
    public async Task Tiny_drags_are_ignored_and_teacher_edits_win_over_the_title_read()
    {
        var gate = new TaskCompletionSource();
        SavedWithScans(pages: 1, count: 1);
        var vm = WithTitleReader((_, _) => { gate.Task.Wait(); return "읽은 제목"; });
        vm.PickedAssignment = vm.Assignments.Single();

        vm.AddQuestionFromPixels(10, 10, 5, 3, 1000, 1000);
        Assert.Empty(vm.Questions);

        vm.AddQuestionFromPixels(50, 200, 900, 250, 1000, 1000);
        vm.Questions[0].Label = "직접 적은 이름";
        gate.SetResult();
        await vm.PendingTitleRead!;

        Assert.Equal("직접 적은 이름", vm.Questions[0].Label);
    }

    [Fact]
    public async Task Drawing_the_area_for_a_chosen_question_keeps_its_name()
    {
        SavedWithScans(pages: 2, count: 2);
        var vm = WithTitleReader((_, _) => "읽은 제목");
        vm.PickedAssignment = vm.Assignments.Single();
        vm.AddQuestionCommand.Execute(null);
        vm.Questions[0].Label = "가설";
        vm.CurrentPageIndex = 1;

        vm.DrawAreaForCommand.Execute(vm.Questions[0]);
        Assert.NotNull(vm.AreaTargetLabel);
        vm.AddQuestionFromPixels(100, 500, 800, 300, 1000, 1000);
        if (vm.PendingTitleRead is Task t) await t;

        var q = Assert.Single(vm.Questions);
        Assert.Equal("가설", q.Label);
        Assert.Equal(1, q.Area?.PageIndex);
        Assert.Null(vm.AreaTarget);

        vm.ClearAreaCommand.Execute(q);
        Assert.Null(q.Area);
    }

    [Fact]
    public void Observation_checkbox_suggests_the_name_and_unchecking_stops_linking()
    {
        SavedWithScans(pages: 1, count: 1);
        _vm.AddQuestionCommand.Execute(null);
        var q = _vm.Questions[0];
        q.Label = "탐구 질문";

        q.IsObserved = true;
        Assert.Equal("탐구 질문", q.Common);
        Assert.Equal("탐구 질문", q.ToSpec().Common);

        q.Common = "탐구 질문 모음";
        q.IsObserved = false;
        Assert.Null(q.ToSpec().Common);
        q.IsObserved = true;
        Assert.Equal("탐구 질문 모음", q.ToSpec().Common);   // 다시 켜면 적어 둔 이름을 쓴다

        q.Common = " ";
        _vm.SaveRegionsCommand.Execute(null);
        Assert.Contains("누적 관찰 문항", _vm.Problem);
    }

    [Fact]
    public void Observation_names_from_saved_assignments_are_offered()
    {
        FillNew("첫째", "2-2");
        _vm.AddQuestionCommand.Execute(null);
        _vm.Questions[0].Label = "질문";
        _vm.Questions[0].IsObserved = true;
        _vm.Questions[0].Common = "탐구 질문";
        _vm.SaveCommand.Execute(null);
        Assert.Null(_vm.Problem);
        FillNew("둘째", "2-2");

        Assert.Equal(["탐구 질문"], _vm.ObservationNames);
        Assert.True(QuestionItem.From(_assignments.List(T).Single().Settings.Questions[0]).IsObserved);
    }

    [Fact]
    public void Save_check_shows_every_page_of_the_reference_submission()
    {
        SavedWithScans(pages: 2, count: 4);

        Assert.Equal([0, 1], _vm.SamplePages.Select(p => p.PageIndex));
        Assert.Equal(_vm.ScanSubmissions[0].Pages[1].WorkingPath, _vm.SamplePages[1].ImagePath);

        _vm.NextReferenceCommand.Execute(null);
        Assert.Equal(_vm.ScanSubmissions[1].Pages[0].WorkingPath, _vm.SamplePages[0].ImagePath);
    }

    [Fact]
    public void Question_area_beyond_the_saved_page_count_is_a_problem()
    {
        SavedWithScans(pages: 1, count: 1);
        _vm.AddQuestionCommand.Execute(null);
        _vm.Questions[0].Area = new QuestionArea(1, new NormalizedRect(0.1, 0.1, 0.5, 0.5));

        _vm.SaveRegionsCommand.Execute(null);

        Assert.Contains("자리를 정한 문항", _vm.Problem);
    }

    [Fact]
    public async Task Only_the_latest_title_read_counts()
    {
        var first = new TaskCompletionSource();
        SavedWithScans(pages: 1, count: 1);
        var vm = WithTitleReader((_, rect) =>
        {
            if (rect.Y < 0.3) { first.Task.Wait(); return "앞 제목"; }
            return "새 제목";
        });
        vm.PickedAssignment = vm.Assignments.Single();

        vm.AddQuestionFromPixels(50, 200, 900, 250, 1000, 1000);
        var stale = vm.PendingTitleRead!;
        vm.DrawAreaForCommand.Execute(vm.Questions[0]);
        vm.AddQuestionFromPixels(50, 500, 900, 250, 1000, 1000);
        await vm.PendingTitleRead!;
        first.SetResult();
        await stale;

        Assert.Equal("새 제목", Assert.Single(vm.Questions).Label);
    }

    [Fact]
    public async Task Saved_question_names_are_never_renamed_and_reads_after_save_are_dropped()
    {
        var gate = new TaskCompletionSource();
        SavedWithScans(pages: 1, count: 1);
        var vm = WithTitleReader((_, _) => { gate.Task.Wait(); return "읽은 제목"; });
        vm.PickedAssignment = vm.Assignments.Single();
        vm.AddQuestionFromPixels(50, 200, 900, 250, 1000, 1000);
        var pending = vm.PendingTitleRead!;
        vm.SaveRegionsCommand.Execute(null);
        Assert.Null(vm.Problem);
        gate.SetResult();
        await pending;
        Assert.Equal("1번", vm.Questions[0].Label);   // 저장한 뒤 끝난 읽기는 버린다
        Assert.False(vm.HasUnsavedRegions);

        vm.DrawAreaForCommand.Execute(vm.Questions[0]);
        vm.AddQuestionFromPixels(50, 500, 900, 250, 1000, 1000);
        if (vm.PendingTitleRead != pending) await vm.PendingTitleRead!;
        Assert.Equal("1번", vm.Questions[0].Label);   // 저장한 이름은 OCR 결과·누적과 이어져 있어 바꾸지 않는다
        Assert.Equal(0.5, vm.Questions[0].Area!.Rect.Y, 3);
    }

    [Fact]
    public void Picked_observation_name_survives_a_list_refresh_in_a_real_dropdown()
    {
        FillNew("첫째", "2-2");
        _vm.AddQuestionCommand.Execute(null);
        _vm.Questions[0].IsObserved = true;
        _vm.Questions[0].Common = "탐구 질문";
        _vm.SaveCommand.Execute(null);
        FillNew("둘째", "2-2");
        _vm.SaveCommand.Execute(null);
        _vm.AddQuestionCommand.Execute(null);
        _vm.AddQuestionCommand.Execute(null);
        var picked = _vm.Questions[0];
        var other = _vm.Questions[1];
        picked.IsObserved = true;
        other.IsObserved = true;

        WpfThread.Run(() =>
        {
            var combo = new System.Windows.Controls.ComboBox { IsEditable = true, ItemsSource = _vm.ObservationNames, DataContext = picked };
            combo.SetBinding(System.Windows.Controls.ComboBox.TextProperty,
                new System.Windows.Data.Binding(nameof(QuestionItem.Common)) { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged, Mode = System.Windows.Data.BindingMode.TwoWay });
            var window = new System.Windows.Window { Content = combo, Left = -10000, Top = -10000, Width = 300, Height = 100, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            combo.SelectedItem = "탐구 질문";
            WpfThread.Pump(window);
            Assert.Equal("탐구 질문", picked.Common);

            other.Common = "새 누적 문항";
            _vm.SaveRegionsCommand.Execute(null);
            WpfThread.Pump(window);

            Assert.Null(_vm.Problem);
            Assert.Equal("탐구 질문", picked.Common);
            Assert.Contains("새 누적 문항", _vm.ObservationNames);
            Assert.False(_vm.HasUnsavedRegions);
            window.Close();
        });
    }

    [Fact]
    public void Save_check_follows_the_page_of_a_file_picked_reference()
    {
        SavedWithScans(pages: 2, count: 2);
        var broken = Path.Combine(_dir, "broken.jpg");
        File.WriteAllBytes(broken, [1, 2, 3]);
        _dialogs.OpenPath = broken;
        _vm.PickReferenceImageCommand.Execute(null);   // 열 수 없는 파일은 알리고 넘어간다
        Assert.Contains("열 수 없습니다", _vm.StatusMessage);

        var file = Path.Combine(_dir, "picked.png");
        var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(40, 60, 96, 96, System.Windows.Media.PixelFormats.Gray8, null, new byte[40 * 60], 40);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var stream = File.Create(file)) encoder.Save(stream);
        _dialogs.OpenPath = file;
        _vm.PickReferenceImageCommand.Execute(null);
        Assert.Equal(0, Assert.Single(_vm.SamplePages).PageIndex);

        _vm.CurrentPageIndex = 1;

        Assert.Equal(1, Assert.Single(_vm.SamplePages).PageIndex);
    }

    [Fact]
    public void New_and_copy_ask_about_drafts_and_start_a_draft_only_when_allowed()
    {
        var started = 0;
        _vm.DraftStarted += () => started++;
        FillNew("첫째", "2-2");
        Assert.Equal(1, started);
        _vm.SaveCommand.Execute(null);
        var saved = _vm.Selected!;
        Assert.False(_vm.CopyFromCommand.CanExecute(null));

        _vm.Name = "고치는 중";
        _dialogs.DraftAnswer = DraftChoice.Stay;
        _vm.NewCommand.Execute(null);
        Assert.Equal(1, started);
        Assert.Equal("고치는 중", _vm.Name);   // 머물면 입력을 그대로 둔다
        _vm.CopyFromCommand.Execute(saved);
        Assert.Equal(1, started);
        Assert.Equal(saved.Id, _vm.Selected?.Id);

        _dialogs.DraftAnswer = DraftChoice.Discard;
        _vm.CopyFromCommand.Execute(saved);
        Assert.Equal(2, started);
        Assert.Null(_vm.Selected);
        Assert.Equal("첫째 복사", _vm.Name);
    }

    [Fact]
    public void Copy_after_saving_in_the_prompt_uses_the_saved_settings()
    {
        FillNew("첫 이름", "2-2");
        _vm.SaveCommand.Execute(null);
        var stale = _vm.Selected!;
        _vm.Name = "고친 이름";
        _dialogs.DraftAnswer = DraftChoice.Save;

        _vm.CopyFromCommand.Execute(stale);

        Assert.Equal("고친 이름 복사", _vm.Name);
    }
}
