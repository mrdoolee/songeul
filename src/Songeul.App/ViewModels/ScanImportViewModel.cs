using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Songeul.App.Services;
using Songeul.Core.Assignments;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.ViewModels;

public sealed record SubmissionView(int Index, IReadOnlyList<ScanPage> Pages, string? Warning)
{
    /// <summary>제출 건 열쇠(누락 쪽을 붙일 때 쓴다).</summary>
    public Guid Key { get; init; } = Pages[0].Id;
}

/// <summary>과제에 스캔(JPG 파일·폴더, 묶음 PDF)을 가져오고 제출 건 묶음을 확인·조정하는 화면.</summary>
public sealed partial class ScanImportViewModel : ObservableObject
{
    private const string ScanFilter = "스캔 파일 (*.jpg;*.jpeg;*.pdf)|*.jpg;*.jpeg;*.pdf";

    private readonly AssignmentRepository _repo;
    private readonly ScanImporter _importer;
    private readonly IFileDialogService _dialogs;
    private readonly string _workRoot;
    private readonly Func<Guid, IReadOnlySet<Guid>>? _processedPages;

    public ObservableCollection<SubmissionView> Submissions { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportFilesCommand), nameof(ImportFolderCommand), nameof(OpenPendingFolderCommand))]
    private Assignment? _assignment;

    /// <summary>가져오기 중에는 파일·폴더 가져오기를 둘 다 막는다.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportFilesCommand), nameof(ImportFolderCommand))]
    private bool _isBusy;

    [ObservableProperty] private bool _forceReimport;
    [ObservableProperty] private string? _importReport;
    [ObservableProperty] private int _pageCount;
    [ObservableProperty] private int _warningCount;
    [ObservableProperty] private string? _statusMessage;

    /// <summary>누락 쪽을 붙일 제출 건 번호(목록의 번호).</summary>
    [ObservableProperty] private int? _attachTargetIndex;
    /// <summary>누락 쪽을 붙일 자리(제출 건 안 몇 쪽째, 1부터). 비우면 끝에 붙인다.</summary>
    [ObservableProperty] private int? _attachSlot;

    /// <param name="processedPages">과제 id → 학생 연결이나 OCR 결과가 있는 쪽 id(연결은 제출 건 열쇠 쪽). 있으면 그 제출 건의 쪽 자리를 옮기지 않는다.</param>
    public ScanImportViewModel(AssignmentRepository repo, ScanImporter importer, IFileDialogService dialogs, string workRoot,
        Func<Guid, IReadOnlySet<Guid>>? processedPages = null)
    {
        _repo = repo;
        _importer = importer;
        _dialogs = dialogs;
        _workRoot = workRoot;
        _processedPages = processedPages;
    }

    partial void OnAssignmentChanged(Assignment? value)
    {
        ImportReport = null;
        Reload();
    }

    private bool HasAssignment() => Assignment is not null;

    private bool CanImport() => Assignment is not null && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanImport))]
    private Task ImportFiles()
    {
        var paths = _dialogs.PickOpenPaths(ScanFilter);
        return paths is null || paths.Count == 0 ? Task.CompletedTask : ImportAsync(paths);
    }

    [RelayCommand(CanExecute = nameof(CanImport))]
    private Task ImportFolder()
    {
        var folder = _dialogs.PickFolder();
        return folder is null ? Task.CompletedTask : ImportAsync([folder]);
    }

    /// <summary>끌어다 놓은 JPG·PDF 파일과 폴더를 가져온다. 과제가 없거나 가져오는 중이면 이유를 알린다.</summary>
    public Task ImportDroppedAsync(IReadOnlyList<string> paths)
    {
        if (Assignment is null)
        {
            StatusMessage = "먼저 위 ‘과제’ 칸에서 스캔을 넣을 과제를 고르세요.";
            return Task.CompletedTask;
        }
        if (IsBusy) return Task.CompletedTask;
        var usable = paths.Where(p => Directory.Exists(p) || IsScanFile(p)).ToList();
        if (usable.Count == 0)
        {
            StatusMessage = "JPG·PDF 파일이나 폴더만 가져올 수 있습니다.";
            return Task.CompletedTask;
        }
        return ImportAsync(usable);
    }

    /// <summary>끌어다 놓을 수 있는 파일(JPG·JPEG·PDF).</summary>
    public static bool IsScanFile(string path)
        => File.Exists(path) && Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".pdf";

    [RelayCommand(CanExecute = nameof(HasAssignment))]
    private void OpenPendingFolder()
    {
        if (Assignment is not null) _dialogs.OpenFolder(AssignmentFolders.For(_workRoot, Assignment).Pending);
    }

    [RelayCommand]
    private void ToggleStartsSubmission(ScanPage? page)
    {
        if (page is null || Assignment is null) return;
        _repo.SetStartsSubmission(page.Id, !page.StartsSubmission);
        Reload();
    }

    /// <summary>나중에 가져온 누락 쪽을 지정한 제출 건에 붙인다. 이미 붙인 쪽이면 떼어 낸다.</summary>
    [RelayCommand]
    private void ToggleAttach(ScanPage? page)
    {
        if (page is null || Assignment is null) return;
        if (page.AttachedTo is not null)
        {
            if (MovesProcessed(page with { AttachedTo = null, AttachedSlot = null }) is int moved)
            {
                StatusMessage = ProcessedMessage(moved);
                return;
            }
            _repo.SetAttachedTo(page.Id, null);
            StatusMessage = "붙인 쪽을 떼었습니다.";
            Reload();
            return;
        }
        var target = Submissions.FirstOrDefault(s => s.Index == AttachTargetIndex);
        // 같은 제출 건 안의 쪽이면 자리만 옮긴다. 제출 건의 열쇠 쪽(묶일 때 첫 쪽)은 그 건에 붙일 수 없다.
        if (target is null || target.Key == page.Id)
        {
            StatusMessage = "붙일 제출 건 번호를 위에 입력하세요(이 쪽에서 시작하는 제출 건이 아닌 것).";
            return;
        }
        var max = Assignment.Settings.PagesPerSubmission;
        if (AttachSlot is int slot && (slot < 1 || slot > max))
        {
            StatusMessage = $"붙일 자리는 1~{max}쪽 가운데 하나로 적으세요(비우면 끝에 붙입니다).";
            return;
        }
        if (AttachSlot is int wanted)
        {
            // 같은 제출 건의 같은 자리에 이미 붙인 쪽이 있으면 막는다.
            if (_repo.Pages(Assignment.Id).Any(p => p.Id != page.Id && p.AttachedTo == target.Key && p.AttachedSlot == wanted))
            {
                StatusMessage = $"제출 건 {target.Index}의 {wanted}쪽 자리에는 이미 붙인 쪽이 있습니다.";
                return;
            }
        }
        if (MovesProcessed(page with { AttachedTo = target.Key, AttachedSlot = AttachSlot }) is int shifted)
        {
            StatusMessage = ProcessedMessage(shifted);
            return;
        }
        _repo.SetAttachedTo(page.Id, target.Key, AttachSlot);
        StatusMessage = AttachSlot is int at
            ? $"이 쪽을 제출 건 {target.Index}의 {at}쪽 자리에 붙였습니다."
            : $"이 쪽을 제출 건 {target.Index} 끝에 붙였습니다.";
        Reload();
    }

    /// <summary>
    /// 쪽 하나를 바꿨을 때 이미 학생 연결이나 OCR을 한 제출 건의 쪽 자리(제출 건, 몇 쪽째)가 하나라도 바뀌면 그 제출 건 번호.
    /// 끝에 새 쪽을 더하는 것은 기존 쪽 자리를 바꾸지 않으므로 괜찮다.
    /// </summary>
    private int? MovesProcessed(ScanPage changed)
    {
        if (Assignment is not Assignment a || _processedPages?.Invoke(a.Id) is not { Count: > 0 } done) return null;
        var pages = _repo.Pages(a.Id);
        var before = PageGrouper.Group(pages, a.Settings.PagesPerSubmission);
        var after = PageGrouper.Group(pages.Select(p => p.Id == changed.Id ? changed : p).ToList(), a.Settings.PagesPerSubmission);
        static Dictionary<Guid, (Guid Key, int Slot)> Places(IReadOnlyList<SubmissionGroup> groups)
            => groups.SelectMany(g => g.Pages.Select((p, i) => (p.Id, Place: (g.Key, i)))).ToDictionary(x => x.Id, x => x.Place);
        var was = Places(before);
        var now = Places(after);
        for (var i = 0; i < before.Count; i++)
        {
            var g = before[i];
            if (!done.Contains(g.Key) && !g.Pages.Any(p => done.Contains(p.Id))) continue;
            if (g.Pages.Any(p => !now.TryGetValue(p.Id, out var at) || at != was[p.Id])) return i + 1;
        }
        return null;
    }

    private static string ProcessedMessage(int index)
        => $"제출 건 {index}은 이미 학생 연결이나 OCR을 했습니다. 그 제출 건의 쪽 자리가 바뀌면 결과가 어긋나므로 이렇게 붙이거나 뗄 수 없습니다. 빠진 쪽은 자리를 비워 끝에 붙이세요.";

    private async Task ImportAsync(IReadOnlyList<string> sources)
    {
        if (Assignment is not Assignment a) return;
        var paths = AssignmentFolders.For(_workRoot, a);
        var force = ForceReimport;
        StatusMessage = "스캔을 가져오는 중입니다…";
        IsBusy = true;
        ImportResult result;
        try
        {
            result = await Task.Run(() => _importer.Import(a, paths, sources, force));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            // 작업 폴더를 만들거나 기록하지 못했다(디스크·권한·DB). 앱을 멈추지 않고 알린다.
            ImportReport = $"가져오지 못했습니다: {ex.Message}";
            StatusMessage = "스캔을 가져오지 못했습니다. 아래 결과를 확인하세요.";
            TryReload();
            return;
        }
        finally
        {
            IsBusy = false;
        }
        ImportReport = Describe(result);
        StatusMessage = $"스캔 {result.Imported.Count}쪽을 가져왔습니다.";
        TryReload();
    }

    /// <summary>가져온 뒤 목록을 다시 읽는다. DB를 읽지 못해도 앱을 멈추지 않고 가져오기 결과는 남긴다.</summary>
    private void TryReload()
    {
        try
        {
            Reload();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            ImportReport += $"\n목록을 다시 읽지 못했습니다: {ex.Message}";
        }
    }

    private static string Describe(ImportResult result)
    {
        var sb = new StringBuilder();
        sb.Append($"가져온 쪽 {result.Imported.Count}");
        if (result.AlreadyImported.Count > 0)
        {
            sb.AppendLine().Append($"이미 가져온 원본 {result.AlreadyImported.Count}개는 건너뛰었습니다");
            sb.Append(" (다시 가져오려면 '다시 가져오기'를 켜세요): ");
            sb.Append(string.Join(", ", result.AlreadyImported.Select(Path.GetFileName)));
        }
        foreach (var f in result.Failed)
            sb.AppendLine().Append($"실패: {Path.GetFileName(f.Path)} — {f.Reason}");
        return sb.ToString();
    }

    private void Reload()
    {
        Submissions.Clear();
        PageCount = 0;
        WarningCount = 0;
        if (Assignment is null)
        {
            Reloaded?.Invoke();
            return;
        }
        var pages = _repo.Pages(Assignment.Id);
        var groups = PageGrouper.Group(pages, Assignment.Settings.PagesPerSubmission);
        for (var i = 0; i < groups.Count; i++)
            Submissions.Add(new SubmissionView(i + 1, groups[i].Pages, groups[i].Warning) { Key = groups[i].Key });
        PageCount = pages.Count;
        WarningCount = groups.Count(g => g.Warning is not null);
        Reloaded?.Invoke();
    }

    /// <summary>제출 건 묶음을 다시 만든 뒤 한 번 알린다(학생 연결 화면 갱신용).</summary>
    public event Action? Reloaded;
}
