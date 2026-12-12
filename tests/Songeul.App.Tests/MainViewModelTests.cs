using Songeul.App.ViewModels;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-main-{Guid.NewGuid():N}");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Shares_term_and_status_between_screens()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        var roster = new RosterRepository(db);
        roster.AddTerm(new Term(2026, 1));
        var main = MainViewModel.Create(db, new FakeDialogs(), Path.Combine(_dir, "work"));

        Assert.Equal(new Term(2026, 1), main.Assignments.Term);

        main.Roster.NewTermYear = 2026;
        main.Roster.NewTermSemester = 2;
        main.Roster.AddTermCommand.Execute(null);
        Assert.Equal(new Term(2026, 2), main.Assignments.Term);

        main.Assignments.SaveCommand.Execute(null); // 이름 없음 → 문제만 표시
        main.Roster.StatusMessage = "명단 메시지";
        Assert.Equal("명단 메시지", main.StatusMessage);
    }

    [Fact]
    public void Next_and_previous_move_between_steps_and_picker_shows_from_step_three()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        var main = MainViewModel.Create(db, new FakeDialogs(), Path.Combine(_dir, "work"));

        Assert.Null(main.PreviousStep);
        Assert.False(main.ShowsAssignmentPicker);
        main.GoNextCommand.Execute(null);
        main.GoNextCommand.Execute(null);
        Assert.Equal(3, main.CurrentStep.Number);
        Assert.True(main.ShowsAssignmentPicker);
        Assert.Equal(4, main.NextStep?.Number);
        Assert.Equal("영역 · 문항", main.NextStep?.Title);
        main.GoPreviousCommand.Execute(null);
        Assert.Equal(2, main.CurrentStep.Number);

        main.SelectedStepIndex = main.Steps.Count - 1;
        Assert.Null(main.NextStep);
        main.GoNextCommand.Execute(null);
        Assert.Equal(9, main.CurrentStep.Number);
        Assert.Equal(["준비", "과제 처리", "결과 활용"], main.Steps.Select(s => s.Group).Distinct());
        Assert.Equal(Enumerable.Range(1, 9), main.Steps.Select(s => s.Number));
        Assert.Equal("4단계 영역 · 문항", main.Steps[3].Label);
    }

    [Fact]
    public void Selected_assignment_flows_to_scan_import()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        var term = new Term(2026, 1);
        new RosterRepository(db).AddTerm(term);
        var a = new Core.Assignments.Assignment(Guid.NewGuid(), term, "과제", new DateOnly(2026, 5, 1), ["2-2"], new Core.Assignments.AssignmentSettings(1, null, []));
        new AssignmentRepository(db).Create(a, []);
        // 명단에 2-2반이 없어 학급이 바뀐 것으로 보이므로 새 과제로 갈 때 버리기를 고른다.
        var main = MainViewModel.Create(db, new FakeDialogs { DraftAnswer = Songeul.App.Services.DraftChoice.Discard }, Path.Combine(_dir, "work"));

        main.Assignments.Selected = main.Assignments.Assignments.Single();

        Assert.Equal(a.Id, main.ScanImport.Assignment?.Id);
        Assert.Equal(a.Id, main.Linking.Assignment?.Id);

        var jpg = Path.Combine(_dir, "src", "a.jpg");
        Infrastructure.Tests.Scans.TestFiles.Jpg(jpg);
        new Infrastructure.Scans.ScanImporter(new AssignmentRepository(db)).Import(a, Core.Assignments.AssignmentFolders.For(Path.Combine(_dir, "work"), a), [jpg]);
        main.ScanImport.Assignment = null;
        main.ScanImport.Assignment = main.Assignments.Selected; // 가져오기 화면 갱신 → 연결 화면도 갱신
        Assert.Single(main.Linking.Rows);

        main.Assignments.NewCommand.Execute(null);
        Assert.Null(main.ScanImport.Assignment);
        Assert.Null(main.Linking.Assignment);
    }

    [Fact]
    public void Staying_on_an_unsaved_screen_keeps_the_step_and_closing_waits()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        new RosterRepository(db).AddTerm(new Term(2026, 1));
        var dialogs = new FakeDialogs { DraftAnswer = Songeul.App.Services.DraftChoice.Stay };
        var main = MainViewModel.Create(db, dialogs, Path.Combine(_dir, "work"));
        main.SelectedStepIndex = 1;
        main.Assignments.Name = "저장 안 한 과제";

        main.GoNextCommand.Execute(null);
        Assert.Equal(1, main.SelectedStepIndex);
        Assert.Single(dialogs.DraftQuestions);
        Assert.False(main.PrepareToClose());

        dialogs.DraftAnswer = Songeul.App.Services.DraftChoice.Discard;
        main.GoNextCommand.Execute(null);
        Assert.Equal(2, main.SelectedStepIndex);
    }

    [Fact]
    public void Deleting_a_roster_student_drops_them_from_the_open_assignment_targets()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        var term = new Term(2026, 1);
        var roster = new RosterRepository(db);
        roster.AddTerm(term);
        Core.Roster.IncomingRosterRow Row(string sn) => new(new Core.Roster.ValidRosterRow(2, sn, "가상" + sn, 2, 2, int.Parse(sn[2..]), "2-2", true), "2-2");
        roster.Apply(term, Core.Roster.RosterDiff.Compute([], [Row("2201"), Row("2202")]), Core.Roster.RosterApplyOptions.None);
        var main = MainViewModel.Create(db, new FakeDialogs(), Path.Combine(_dir, "work"));
        main.Assignments.NewCommand.Execute(null);
        main.Assignments.Name = "대상 과제";
        main.Assignments.Classes.Single().Selected = true;
        Assert.Equal(2, main.Assignments.Targets.Count);
        var gone = main.Roster.Entries.First();

        main.Roster.DeleteStudentCommand.Execute(gone);
        main.Assignments.SaveCommand.Execute(null);

        Assert.DoesNotContain(main.Assignments.Targets, t => t.Entry.StudentId == gone.StudentId);
        Assert.DoesNotContain(gone.StudentId, new AssignmentRepository(db).Targets(main.Assignments.Selected!.Id));
    }

    [Fact]
    public void Clearing_status_lets_the_same_message_show_again()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        var main = MainViewModel.Create(db, new FakeDialogs(), Path.Combine(_dir, "work"));
        var shown = 0;
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.StatusMessage) && main.StatusMessage == "같은 알림") shown++;
        };
        main.Assignments.StatusMessage = "같은 알림";
        main.ClearStatusMessages();
        main.Assignments.StatusMessage = "같은 알림";
        Assert.Equal(2, shown);
        Assert.False(main.IsWorking);
    }

    [Fact]
    public void Closing_asks_about_an_unsaved_student_edit()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        var term = new Term(2026, 1);
        var roster = new RosterRepository(db);
        roster.AddTerm(term);
        roster.Apply(term, Core.Roster.RosterDiff.Compute([], [new(new Core.Roster.ValidRosterRow(2, "2201", "가상하나", 2, 2, 1, "2-2", true), "2-2")]), Core.Roster.RosterApplyOptions.None);
        var dialogs = new FakeDialogs { DraftAnswer = Songeul.App.Services.DraftChoice.Stay };
        var main = MainViewModel.Create(db, dialogs, Path.Combine(_dir, "work"));
        main.Roster.EditStudentCommand.Execute(main.Roster.Entries.Single());
        main.Roster.Editing!.Name = "가상고침";

        Assert.False(main.PrepareToClose());
        dialogs.DraftAnswer = Songeul.App.Services.DraftChoice.Discard;
        Assert.True(main.PrepareToClose());
        Assert.Equal("가상하나", roster.Load(term).Single().Name);
    }
}
