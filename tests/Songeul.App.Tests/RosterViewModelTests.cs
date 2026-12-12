using Songeul.App.Services;
using Songeul.App.ViewModels;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Xlsx;

namespace Songeul.App.Tests;

internal sealed class FakeDialogs : IFileDialogService
{
    public string? OpenPath { get; set; }
    public string? SavePath { get; set; }
    public string? PickOpenPath(string filter) => OpenPath;
    public string? PickSavePath(string defaultFileName, string filter) => SavePath;
    public IReadOnlyList<string>? OpenPaths { get; set; }
    public string? Folder { get; set; }
    public IReadOnlyList<string>? PickOpenPaths(string filter) => OpenPaths;
    public string? PickFolder() => Folder;
    public List<string> OpenedFolders { get; } = [];
    public void OpenFolder(string path) => OpenedFolders.Add(path);
    public List<string> OpenedLinks { get; } = [];
    public void OpenLink(string url) => OpenedLinks.Add(url);
    public List<string> OpenedFiles { get; } = [];
    public void OpenFile(string path) => OpenedFiles.Add(path);
    public List<string> Copied { get; } = [];
    public void CopyText(string text) => Copied.Add(text);
    public List<string> CopiedSecrets { get; } = [];
    public void CopySecret(string text) => CopiedSecrets.Add(text);
    public bool ConfirmAnswer { get; set; } = true;
    public List<string> Confirmations { get; } = [];
    public bool Confirm(string title, string message)
    {
        Confirmations.Add(message);
        return ConfirmAnswer;
    }
    public Songeul.App.Services.DraftChoice DraftAnswer { get; set; } = Songeul.App.Services.DraftChoice.Save;
    public List<string> DraftQuestions { get; } = [];
    public Songeul.App.Services.DraftChoice AskSaveDraft(string title, string message)
    {
        DraftQuestions.Add(message);
        return DraftAnswer;
    }
    public List<string> Notices { get; } = [];
    public void Notify(string title, string message) => Notices.Add(message);
    public List<string> Recycled { get; } = [];
    public void MoveToRecycleBin(string file)
    {
        Recycled.Add(file);
        File.Delete(file);
    }
}

public sealed class RosterViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-vm-{Guid.NewGuid():N}");
    private readonly RosterRepository _repo;
    private readonly FakeDialogs _dialogs = new();
    private readonly RosterViewModel _vm;

    public RosterViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        _repo = new RosterRepository(db);
        _repo.AddTerm(new Term(2026, 1));
        _vm = new RosterViewModel(_repo, _dialogs);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void ImportSheet(params object?[][] rows)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.xlsx");
        using (var xlsx = new XlsxBuilder().Sheet("명단", rows).Build())
        using (var file = File.Create(path)) xlsx.CopyTo(file);
        _dialogs.OpenPath = path;
        _vm.ImportCommand.Execute(null);
    }

    [Fact]
    public void Loads_terms_and_selects_latest()
    {
        Assert.Equal(new Term(2026, 1), _vm.SelectedTerm);
        Assert.Single(_vm.Terms);
    }

    [Fact]
    public void Add_term_selects_it()
    {
        _vm.NewTermYear = 2026;
        _vm.NewTermSemester = 2;
        _vm.AddTermCommand.Execute(null);
        Assert.Equal(new Term(2026, 2), _vm.SelectedTerm);
        Assert.Equal(2, _vm.Terms.Count);
    }

    [Fact]
    public void Import_grade_class_number_sheet_previews_composed_numbers()
    {
        ImportSheet(["학년", "반", "번호", "이름"], [2, 2, 1, "가상학생"]);

        var row = Assert.Single(_vm.Preview);
        Assert.Equal("2201", row.StudentNumber);
        Assert.True(row.Composed);
        Assert.Equal("2-2", row.ClassLabel);
        Assert.True(_vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void Changing_number_pad_recomputes_preview()
    {
        ImportSheet(["학년", "반", "번호", "이름"], [2, 2, 1, "가상학생"]);
        _vm.NumberPad = 3;
        Assert.Equal("22001", Assert.Single(_vm.Preview).StudentNumber);
    }

    [Fact]
    public void Apply_disabled_when_errors()
    {
        ImportSheet(["학번", "이름"], ["2201", "가"], ["2201", "나"]);
        Assert.NotEmpty(_vm.Issues);
        Assert.False(_vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void Apply_disabled_when_class_unassigned_until_prefix_given()
    {
        ImportSheet(["학번", "이름"], ["2201", "가"]);
        Assert.False(_vm.ApplyCommand.CanExecute(null));
        Assert.NotNull(Assert.Single(_vm.Preview).Problem);

        _vm.Prefixes.Add(new PrefixRow { Prefix = "22", ClassLabel = "2-2" });
        _vm.RefreshPreviewCommand.Execute(null);

        Assert.Equal("2-2", Assert.Single(_vm.Preview).ClassLabel);
        Assert.True(_vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void Missing_headers_are_reported()
    {
        ImportSheet(["학번", "학년"], ["2201", 2]);
        Assert.Contains("이름", _vm.HeaderProblem);
        Assert.False(_vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void Apply_saves_and_reloads_entries()
    {
        ImportSheet(["학번", "이름", "학급"], ["0107", "가", "1-1"]);
        _vm.ApplyCommand.Execute(null);

        var entry = Assert.Single(_vm.Entries);
        Assert.Equal("0107", entry.StudentNumber);
        Assert.Empty(_vm.Preview);
        Assert.Single(_repo.Load(new Term(2026, 1)));
    }

    [Fact]
    public void Reimport_lists_missing_students_and_withdraws_selected()
    {
        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"], ["2202", "나", "2-2"]);
        _vm.ApplyCommand.Execute(null);

        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"]);
        var missing = Assert.Single(_vm.Missing);
        Assert.Equal("2202", missing.Entry.StudentNumber);

        missing.Withdraw = true;
        _vm.WithdrawOn = new DateTime(2026, 5, 1);
        _vm.ApplyCommand.Execute(null);

        var withdrawn = _repo.Load(new Term(2026, 1)).Single(e => e.StudentNumber == "2202");
        Assert.Equal(new DateOnly(2026, 5, 1), withdrawn.WithdrawnOn);
    }

    [Fact]
    public void Switching_term_discards_imported_workbook()
    {
        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"]);
        _vm.NewTermYear = 2026;
        _vm.NewTermSemester = 2;
        _vm.AddTermCommand.Execute(null);

        _vm.NumberPad = 3;

        Assert.Empty(_vm.Preview);
        Assert.False(_vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void Editing_prefix_recomputes_preview_without_refresh()
    {
        ImportSheet(["학번", "이름"], ["2201", "가"]);
        var prefix = new PrefixRow { Prefix = "22", ClassLabel = "2-2" };
        _vm.Prefixes.Add(prefix);
        Assert.True(_vm.ApplyCommand.CanExecute(null));

        prefix.Prefix = "33";

        Assert.False(_vm.ApplyCommand.CanExecute(null));
        Assert.NotNull(Assert.Single(_vm.Preview).Problem);
    }

    [Fact]
    public void Empty_import_can_apply_selected_withdrawals()
    {
        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"], ["2202", "나", "2-2"]);
        _vm.ApplyCommand.Execute(null);

        ImportSheet(["학번", "이름", "학급"]);
        Assert.Equal(2, _vm.Missing.Count);
        Assert.False(_vm.ApplyCommand.CanExecute(null));

        _vm.Missing[0].Withdraw = true;
        Assert.True(_vm.ApplyCommand.CanExecute(null));
        _vm.ApplyCommand.Execute(null);

        Assert.Single(_repo.Load(new Term(2026, 1)), e => e.WithdrawnOn is not null);
    }

    [Fact]
    public void Pairing_missing_with_added_keeps_student_id()
    {
        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"]);
        _vm.ApplyCommand.Execute(null);
        var id = Assert.Single(_vm.Entries).StudentId;

        ImportSheet(["학번", "이름", "학급"], ["2209", "가", "2-2"]);
        var missing = Assert.Single(_vm.Missing);
        missing.RenumberTo = Assert.Single(missing.RenumberOptions);
        _vm.ApplyCommand.Execute(null);

        var entry = Assert.Single(_vm.Entries);
        Assert.Equal(("2209", id), (entry.StudentNumber, entry.StudentId));
    }

    [Fact]
    public void Same_added_row_paired_twice_blocks_apply()
    {
        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"], ["2202", "나", "2-2"]);
        _vm.ApplyCommand.Execute(null);

        ImportSheet(["학번", "이름", "학급"], ["2209", "가", "2-2"]);
        foreach (var m in _vm.Missing) m.RenumberTo = m.RenumberOptions[0];

        Assert.False(_vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public void Reimport_added_student_gets_enroll_date()
    {
        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"]);
        Assert.False(_vm.NeedsEnrollDate);
        _vm.ApplyCommand.Execute(null);

        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"], ["2202", "나", "2-2"]);
        Assert.True(_vm.NeedsEnrollDate);
        _vm.EnrollOn = new DateTime(2026, 4, 1);
        _vm.ApplyCommand.Execute(null);

        Assert.Equal(new DateOnly(2026, 4, 1), _repo.Load(new Term(2026, 1)).Single(e => e.StudentNumber == "2202").EnrolledOn);
    }

    [Fact]
    public void Apply_conflict_shows_message_instead_of_throwing()
    {
        ImportSheet(["학번", "이름", "학급"], ["2201", "가", "2-2"]);
        _vm.ApplyCommand.Execute(null);

        ImportSheet(["학번", "이름", "학급"], ["2201", "가나", "2-2"]);
        var term = new Term(2026, 1);
        var other = Core.Roster.RosterDiff.Compute(_repo.Load(term),
            [new Core.Roster.IncomingRosterRow(new Core.Roster.ValidRosterRow(2, "2201", "다른이름", null, null, null, "2-2", false), "2-2")]);
        _repo.Apply(term, other, Core.Roster.RosterApplyOptions.None);

        _vm.ApplyCommand.Execute(null);

        Assert.Contains("다시", _vm.StatusMessage);
        Assert.Equal("다른이름", Assert.Single(_repo.Load(term)).Name);
    }

    [Fact]
    public void Save_sample_writes_file()
    {
        _dialogs.SavePath = Path.Combine(_dir, "sample.xlsx");
        _vm.SaveSampleCommand.Execute(null);
        Assert.True(File.Exists(_dialogs.SavePath));
    }

    [Fact]
    public void Cancelled_dialogs_do_nothing()
    {
        _dialogs.OpenPath = null;
        _vm.ImportCommand.Execute(null);
        Assert.Empty(_vm.Preview);
    }

    private void SeedRoster()
    {
        ImportSheet(["학년", "반", "번호", "이름"], [2, 2, 1, "가상하나"], [2, 2, 2, "가상둘"]);
        _vm.ApplyCommand.Execute(null);
        Assert.Equal(2, _vm.Entries.Count);
    }

    [Fact]
    public void Editing_a_student_saves_and_validates()
    {
        SeedRoster();
        var first = _vm.Entries[0];
        _vm.EditStudentCommand.Execute(first);
        Assert.NotNull(_vm.Editing);
        _vm.Editing!.Name = " ";
        _vm.SaveStudentCommand.Execute(null);
        Assert.Contains("이름", _vm.EditProblem);

        _vm.Editing.Name = "가상고침";
        _vm.Editing.StudentNumber = _vm.Entries[1].StudentNumber;
        _vm.SaveStudentCommand.Execute(null);
        Assert.Contains("이미", _vm.EditProblem);   // 다른 학생 학번

        _vm.Editing.StudentNumber = "2209";
        _vm.SaveStudentCommand.Execute(null);
        Assert.Null(_vm.EditProblem);
        Assert.Null(_vm.Editing);
        Assert.Contains(_vm.Entries, e => e.StudentId == first.StudentId && e.Name == "가상고침" && e.StudentNumber == "2209");
    }

    [Fact]
    public void Deleting_a_student_asks_first()
    {
        SeedRoster();
        var first = _vm.Entries[0];
        _dialogs.ConfirmAnswer = false;
        _vm.DeleteStudentCommand.Execute(first);
        Assert.Equal(2, _vm.Entries.Count);

        _dialogs.ConfirmAnswer = true;
        _vm.DeleteStudentCommand.Execute(first);
        Assert.Single(_vm.Entries);
        Assert.Equal(2, _dialogs.Confirmations.Count);
        Assert.DoesNotContain(_vm.Entries, e => e.StudentId == first.StudentId);
    }

    [Fact]
    public void Invalid_numbers_block_saving_and_switching_term_drops_the_editor()
    {
        SeedRoster();
        var first = _vm.Entries[0];
        _vm.EditStudentCommand.Execute(first);
        _vm.Editing!.Name = "가상고침";
        _vm.Editing.Number = "삼";
        _vm.SaveStudentCommand.Execute(null);
        Assert.Contains("숫자", _vm.EditProblem);
        Assert.NotNull(_vm.Editing);
        Assert.Contains(_vm.Entries, e => e.StudentId == first.StudentId && e.Name == first.Name);   // 저장 안 됨

        _vm.NewTermYear = 2026;
        _vm.NewTermSemester = 2;
        _dialogs.DraftAnswer = Songeul.App.Services.DraftChoice.Discard;
        _vm.AddTermCommand.Execute(null);
        Assert.Equal(new Term(2026, 2), _vm.SelectedTerm);
        Assert.Null(_vm.Editing);
    }

    [Fact]
    public void Unsaved_student_edit_asks_before_switching_term()
    {
        SeedRoster();
        var term = _vm.SelectedTerm!;
        var other = new Term(term.SchoolYear, term.Semester == 1 ? 2 : 1);
        _repo.AddTerm(other);
        _vm.NewTermYear = other.SchoolYear;
        _vm.NewTermSemester = other.Semester;
        _vm.AddTermCommand.Execute(null);   // 고치는 학생이 없으면 묻지 않는다
        Assert.Empty(_dialogs.DraftQuestions);
        _vm.SelectedTerm = term;

        var first = _vm.Entries[0];
        _vm.EditStudentCommand.Execute(first);
        _vm.Editing!.Name = "가상고침";

        _dialogs.DraftAnswer = Songeul.App.Services.DraftChoice.Stay;
        _vm.SelectedTerm = other;
        Assert.Equal(term, _vm.SelectedTerm);   // 머물면 학기를 되돌린다
        Assert.Equal("가상고침", _vm.Editing?.Name);
        Assert.False(_vm.ConfirmLeaveEdit());
        _vm.SelectedTerm = null;   // 목록에서 선택 해제(Ctrl+클릭)도 묻고, 머물면 되돌린다
        Assert.Equal(term, _vm.SelectedTerm);
        Assert.NotNull(_vm.Editing);

        _dialogs.DraftAnswer = Songeul.App.Services.DraftChoice.Save;
        _vm.SelectedTerm = other;
        Assert.Equal(other, _vm.SelectedTerm);
        Assert.Null(_vm.Editing);
        Assert.Contains(_repo.Load(term), e => e.StudentId == first.StudentId && e.Name == "가상고침");
    }
}
