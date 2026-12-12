using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Scans;

namespace Songeul.App.Tests;

public sealed class ScanImportViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-svm-{Guid.NewGuid():N}");
    private readonly FakeDialogs _dialogs = new();
    private readonly AssignmentRepository _repo;
    private readonly ScanImportViewModel _vm;
    private readonly string _work;

    public ScanImportViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        new RosterRepository(db).AddTerm(new Term(2026, 1));
        _repo = new AssignmentRepository(db);
        _work = Path.Combine(_dir, "work");
        _vm = new ScanImportViewModel(_repo, new ScanImporter(_repo), _dialogs, _work);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private Assignment Create(int pages)
    {
        var a = new Assignment(Guid.NewGuid(), new Term(2026, 1), $"과제{pages}", new DateOnly(2026, 5, 1), ["2-2"], new AssignmentSettings(pages, null, []));
        _repo.Create(a, []);
        return a;
    }

    private string[] Jpgs(params string[] names)
    {
        var paths = names.Select(n => Path.Combine(_dir, "src", n)).ToArray();
        foreach (var p in paths) TestFiles.Jpg(p);
        return paths;
    }

    [Fact]
    public async Task Import_files_groups_by_pages_per_submission()
    {
        _vm.Assignment = Create(2);
        _dialogs.OpenPaths = Jpgs("a.jpg", "b.jpg", "c.jpg");

        await _vm.ImportFilesCommand.ExecuteAsync(null);

        Assert.Equal(2, _vm.Submissions.Count);
        Assert.Equal(2, _vm.Submissions[0].Pages.Count);
        Assert.Null(_vm.Submissions[0].Warning);
        Assert.NotNull(_vm.Submissions[1].Warning);
        Assert.Equal(1, _vm.WarningCount);
        Assert.Contains("3", _vm.ImportReport);
    }

    [Fact]
    public async Task Import_folder_uses_picked_folder()
    {
        _vm.Assignment = Create(1);
        Jpgs("a.jpg", "b.jpg");
        _dialogs.Folder = Path.Combine(_dir, "src");

        await _vm.ImportFolderCommand.ExecuteAsync(null);

        Assert.Equal(2, _vm.Submissions.Count);
    }

    [Fact]
    public async Task Toggle_start_regroups()
    {
        _vm.Assignment = Create(2);
        _dialogs.OpenPaths = Jpgs("a.jpg", "b.jpg", "c.jpg", "d.jpg");
        await _vm.ImportFilesCommand.ExecuteAsync(null);
        var second = _vm.Submissions[0].Pages[1];

        _vm.ToggleStartsSubmissionCommand.Execute(second);

        Assert.Equal([1, 2, 1], _vm.Submissions.Select(s => s.Pages.Count));
        Assert.True(_repo.Pages(_vm.Assignment.Id).Single(p => p.Id == second.Id).StartsSubmission);
    }

    /// <summary>3쪽 학습지의 가운데 쪽이 빠졌다가 나중에 들어오면, 교사가 정한 자리(2쪽)에 넣고 제출 건 열쇠는 그대로다.</summary>
    [Fact]
    public async Task Missing_middle_page_is_attached_into_its_slot()
    {
        _vm.Assignment = Create(3);
        // 첫 학생은 2쪽이 빠졌다: 경계를 바로잡아 [a1 a3] [b1 b2 b3]으로 묶는다.
        _dialogs.OpenPaths = Jpgs("a1.jpg", "a3.jpg", "b1.jpg", "b2.jpg", "b3.jpg");
        await _vm.ImportFilesCommand.ExecuteAsync(null);
        _vm.ToggleStartsSubmissionCommand.Execute(_vm.Submissions[0].Pages[2]);
        Assert.Equal([2, 3], _vm.Submissions.Select(s => s.Pages.Count));
        var key = _vm.Submissions[0].Key;
        _dialogs.OpenPaths = Jpgs("a2.jpg");
        await _vm.ImportFilesCommand.ExecuteAsync(null);
        var late = _vm.Submissions.Last().Pages.Single();

        _vm.AttachTargetIndex = 1;
        _vm.AttachSlot = 4;
        _vm.ToggleAttachCommand.Execute(late);
        Assert.Contains("1~3", _vm.StatusMessage);
        Assert.Null(_repo.Pages(_vm.Assignment.Id).Single(p => p.Id == late.Id).AttachedTo);

        _vm.AttachSlot = 2;
        _vm.ToggleAttachCommand.Execute(late);
        Assert.Equal(2, _vm.Submissions.Count);
        Assert.Equal(["a1", "a2", "a3"], _vm.Submissions[0].Pages.Select(p => Path.GetFileNameWithoutExtension(p.SourcePath)));
        Assert.All(_vm.Submissions, s => Assert.Null(s.Warning));
        Assert.Equal(key, _vm.Submissions[0].Key);
        Assert.Equal(2, _repo.Pages(_vm.Assignment.Id).Single(p => p.Id == late.Id).AttachedSlot);

        // 떼면 자리도 지운다.
        _vm.ToggleAttachCommand.Execute(_vm.Submissions[0].Pages[1]);
        Assert.Null(_repo.Pages(_vm.Assignment.Id).Single(p => p.Id == late.Id).AttachedSlot);
    }

    /// <summary>이미 연결·OCR을 한 제출 건에는 가운데 자리로 넣거나 가운데서 떼지 못한다(뒤쪽 쪽 자리가 밀려 결과가 어긋남). 끝에는 붙일 수 있다.</summary>
    [Fact]
    public async Task Processed_submission_only_takes_pages_at_the_end()
    {
        var processed = new HashSet<Guid>();
        var vm = new ScanImportViewModel(_repo, new ScanImporter(_repo), _dialogs, _work, _ => processed) { Assignment = Create(3) };
        _dialogs.OpenPaths = Jpgs("c1.jpg", "c3.jpg", "d1.jpg", "d2.jpg", "d3.jpg");
        await vm.ImportFilesCommand.ExecuteAsync(null);
        vm.ToggleStartsSubmissionCommand.Execute(vm.Submissions[0].Pages[2]);
        processed.Add(vm.Submissions[0].Key);   // 첫 제출 건은 이미 학생 연결함
        _dialogs.OpenPaths = Jpgs("c2.jpg");
        await vm.ImportFilesCommand.ExecuteAsync(null);
        var late = vm.Submissions.Last().Pages.Single();

        vm.AttachTargetIndex = 1;
        vm.AttachSlot = 2;
        vm.ToggleAttachCommand.Execute(late);
        Assert.Contains("붙이거나 뗄 수 없습니다", vm.StatusMessage);
        Assert.Null(_repo.Pages(vm.Assignment.Id).Single(p => p.Id == late.Id).AttachedTo);

        vm.AttachSlot = null;
        vm.ToggleAttachCommand.Execute(late);
        Assert.Equal(["c1", "c3", "c2"], vm.Submissions[0].Pages.Select(p => Path.GetFileNameWithoutExtension(p.SourcePath)));

        // 처리한 제출 건 안에서 자리를 바꾸거나, 처리한 제출 건에서 쪽을 빼 다른 건에 붙이는 것도 막는다.
        vm.AttachTargetIndex = 1;
        vm.AttachSlot = 1;
        vm.ToggleAttachCommand.Execute(vm.Submissions[0].Pages[1]);
        Assert.Contains("붙이거나 뗄 수 없습니다", vm.StatusMessage);
        vm.AttachSlot = null;
        vm.AttachTargetIndex = 2;
        vm.ToggleAttachCommand.Execute(vm.Submissions[0].Pages[1]);
        Assert.Contains("붙이거나 뗄 수 없습니다", vm.StatusMessage);
        Assert.Equal(["c1", "c3", "c2"], vm.Submissions[0].Pages.Select(p => Path.GetFileNameWithoutExtension(p.SourcePath)));
        vm.AttachTargetIndex = 1;

        // 같은 자리에 두 번 붙이지 못한다.
        processed.Clear();
        vm.ToggleAttachCommand.Execute(vm.Submissions[0].Pages[2]);   // 떼기
        vm.AttachSlot = 2;
        vm.ToggleAttachCommand.Execute(late);
        _dialogs.OpenPaths = Jpgs("c2b.jpg");
        await vm.ImportFilesCommand.ExecuteAsync(null);
        vm.ToggleAttachCommand.Execute(vm.Submissions.Last().Pages.Single());
        Assert.Contains("이미 붙인 쪽이 있습니다", vm.StatusMessage);
    }

    /// <summary>나중에 넣은 쪽이 같은 제출 건 끝에 묶였으면, 그 건 안에서 정한 자리로 옮길 수 있다.</summary>
    [Fact]
    public async Task Page_in_the_same_submission_moves_to_its_slot()
    {
        _vm.Assignment = Create(3);
        _dialogs.OpenPaths = Jpgs("b1.jpg", "b3.jpg");
        await _vm.ImportFilesCommand.ExecuteAsync(null);
        _dialogs.OpenPaths = Jpgs("b2.jpg");
        await _vm.ImportFilesCommand.ExecuteAsync(null);
        var group = Assert.Single(_vm.Submissions);
        Assert.Equal(["b1", "b3", "b2"], group.Pages.Select(p => Path.GetFileNameWithoutExtension(p.SourcePath)));

        _vm.AttachTargetIndex = 1;
        _vm.AttachSlot = 2;
        _vm.ToggleAttachCommand.Execute(group.Pages[2]);
        Assert.Equal(["b1", "b2", "b3"], Assert.Single(_vm.Submissions).Pages.Select(p => Path.GetFileNameWithoutExtension(p.SourcePath)));
        Assert.Equal(group.Key, _vm.Submissions[0].Key);

        // 열쇠 쪽(첫 쪽)은 자기 건에 붙일 수 없다.
        _vm.ToggleAttachCommand.Execute(_vm.Submissions[0].Pages[0]);
        Assert.Null(_repo.Pages(_vm.Assignment.Id).Single(p => p.Id == group.Key).AttachedTo);
    }

    [Fact]
    public async Task Report_lists_failures_and_skips()
    {
        _vm.Assignment = Create(1);
        var good = Jpgs("a.jpg");
        var bad = Path.Combine(_dir, "src", "가짜.jpg");
        File.WriteAllText(bad, "x");
        _dialogs.OpenPaths = [.. good, bad];
        await _vm.ImportFilesCommand.ExecuteAsync(null);

        _dialogs.OpenPaths = good;
        await _vm.ImportFilesCommand.ExecuteAsync(null);

        Assert.Contains("이미 가져온", _vm.ImportReport);
        _dialogs.OpenPaths = [bad];
        await _vm.ImportFilesCommand.ExecuteAsync(null);
        Assert.Contains("가짜.jpg", _vm.ImportReport);
    }

    [Fact]
    public async Task Switching_assignment_loads_its_pages()
    {
        var first = Create(1);
        _vm.Assignment = first;
        _dialogs.OpenPaths = Jpgs("a.jpg");
        await _vm.ImportFilesCommand.ExecuteAsync(null);

        _vm.Assignment = Create(2);
        Assert.Empty(_vm.Submissions);

        _vm.Assignment = first;
        Assert.Single(_vm.Submissions);
    }

    [Fact]
    public async Task Import_commands_share_busy_state()
    {
        _vm.Assignment = Create(1);
        var pdf = Path.Combine(_dir, "src", "큰묶음.pdf");
        TestFiles.Pdf(pdf, 30);
        _dialogs.OpenPaths = [pdf];

        var running = _vm.ImportFilesCommand.ExecuteAsync(null);
        Assert.False(_vm.ImportFolderCommand.CanExecute(null));
        Assert.False(_vm.ImportFilesCommand.CanExecute(null));
        await running;
        Assert.True(_vm.ImportFolderCommand.CanExecute(null));
    }

    [Fact]
    public void Commands_need_an_assignment()
    {
        Assert.False(_vm.ImportFilesCommand.CanExecute(null));
        _vm.Assignment = Create(1);
        Assert.True(_vm.ImportFilesCommand.CanExecute(null));
    }

    [Fact]
    public void Open_pending_folder_opens_assignment_folder()
    {
        var a = Create(1);
        _vm.Assignment = a;
        _vm.OpenPendingFolderCommand.Execute(null);
        Assert.Equal([AssignmentFolders.For(_work, a).Pending], _dialogs.OpenedFolders);
    }

    [Fact]
    public async Task Dropped_files_and_folders_are_imported_and_other_files_ignored()
    {
        await _vm.ImportDroppedAsync(Jpgs("x.jpg"));
        Assert.Contains("과제", _vm.StatusMessage);   // 과제 없이 놓으면 알린다

        _vm.Assignment = Create(1);
        var text = Path.Combine(_dir, "memo.txt");
        File.WriteAllText(text, "x");
        await _vm.ImportDroppedAsync([text]);
        Assert.Contains("JPG", _vm.StatusMessage);
        Assert.Empty(_vm.Submissions);

        Jpgs("a.jpg", "b.jpg");
        await _vm.ImportDroppedAsync([Path.Combine(_dir, "src"), text]);
        Assert.Equal(3, _vm.Submissions.Count);   // 폴더의 a·b·x
    }

    [Fact]
    public async Task Storage_failure_while_importing_is_reported_not_thrown()
    {
        var blocked = Path.Combine(_dir, "blocked");
        File.WriteAllText(blocked, "작업 폴더 자리에 파일");   // 작업 폴더를 만들 수 없다
        var vm = new ScanImportViewModel(_repo, new ScanImporter(_repo), _dialogs, blocked) { Assignment = Create(1) };

        await vm.ImportDroppedAsync(Jpgs("a.jpg"));

        Assert.Contains("가져오지 못했습니다", vm.ImportReport);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Database_failure_on_drop_keeps_the_report_and_does_not_throw()
    {
        var vm = new ScanImportViewModel(_repo, new ScanImporter(_repo), _dialogs, _work) { Assignment = Create(1) };
        var files = Jpgs("a.jpg");
        // DB 파일을 표가 없는 빈 파일로 바꿔 가져오기와 목록 읽기가 모두 실패하게 한다
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var f in Directory.GetFiles(_dir, "app.db-*")) File.Delete(f);
        File.WriteAllBytes(Path.Combine(_dir, "app.db"), []);

        await vm.ImportDroppedAsync(files);

        Assert.Contains("가져오지 못했습니다", vm.ImportReport);
        Assert.Contains("목록을 다시 읽지 못했습니다", vm.ImportReport);
        Assert.False(vm.IsBusy);
    }
}
