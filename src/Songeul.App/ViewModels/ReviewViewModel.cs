using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Songeul.App.Services;
using Songeul.Core.Assignments;
using Songeul.Core.Ocr;
using Songeul.Core.Submissions;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.ViewModels;

/// <summary>문항 하나: OCR 값과 교사가 고친 값.</summary>
public sealed partial class ReviewItem : ObservableObject
{
    public required string Label { get; init; }
    public required string OcrText { get; init; }
    public required bool Illegible { get; init; }

    /// <summary>4단계에서 정한 문항인데 OCR 결과에 없다(답을 직접 적거나 박스로 다시 읽는다).</summary>
    public bool NotRead { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEdited))]
    private string _text = "";

    public bool IsEdited => !string.Equals(Text, OcrText, StringComparison.Ordinal);
}

/// <summary>제출 건 안 한 쪽: 원본, OCR 전문·문항, 교사 수정.</summary>
public sealed partial class ReviewPage : ObservableObject
{
    public required Core.Scans.ScanPage Page { get; init; }
    public required int Number { get; init; }
    public required PageOcrResult? Result { get; init; }
    public required string OcrFullText { get; init; }
    public ObservableCollection<ReviewItem> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullTextEdited))]
    private string _fullText = "";

    public bool FullTextEdited => !string.Equals(FullText, OcrFullText, StringComparison.Ordinal);

    public string Title => $"{Number}쪽";

    public string EngineText => Result is null ? "OCR 결과 없음"
        : $"{EngineCatalog.Label(Result.Settings.Engine)} · {Result.Usage?.ActualModel ?? Result.Settings.Model} · 강도 {Result.Settings.Effort ?? "기본"}";
}

public sealed record ReviewSubmission(SubmissionInfo Info, bool NeedsArchive = false)
{
    public string ArchiveHint => NeedsArchive ? "파일 정리 전" : "";
    public string Title => $"제출 건 {Info.Index}";
    public string StudentLabel => Info.Student is { } s ? $"{s.StudentNumber} {s.Name}" : "학생 미정";
    public string RoleLabel => Info.Verdict.Role switch
    {
        SubmissionRole.Current => "현재 제출본",
        SubmissionRole.Previous => "이전 제출본",
        SubmissionRole.WaitingReplacement => "교체본 대기",
        _ => "",
    };
    public string FolderLabel => Info.Verdict.Folder switch
    {
        ArchiveFolder.Done => "처리됨",
        ArchiveFolder.Unsorted => "분류안됨",
        _ => "처리전",
    };
    public string FolderTone => Info.Verdict.Folder switch { ArchiveFolder.Done => "ok", ArchiveFolder.Unsorted => "danger", _ => "neutral" };
    public string? Reason => Info.Verdict.Reason;
    public bool HasIssue => Info.Verdict.Folder != ArchiveFolder.Done || Info.Group.Pages.Any(p => Info.MissingLabels(p.Id).Count > 0) || Info.Edits.Count == 0 && Info.Results.Values.Any(r => r.Result.Items.Any(i => i.Illegible));
}

/// <summary>
/// 좌우 검토: 왼쪽 원본(확대·박스 지정), 오른쪽 OCR 전문과 문항별 값(수정). 박스 재인식, 이전 제출본 열기, 파일 정리.
/// </summary>
public sealed partial class ReviewViewModel : ObservableObject
{
    private readonly SubmissionOverview _overview;
    private readonly ReviewRepository _reviews;
    private readonly OcrRepository _ocr;
    private readonly OcrRunner _runner;
    private readonly FileArchiver _archiver;
    private readonly IFileDialogService _dialogs;
    private readonly string _workRoot;
    private List<ReviewSubmission> _all = [];

    public ObservableCollection<ReviewSubmission> Submissions { get; } = [];
    public ObservableCollection<ReviewPage> Pages { get; } = [];

    [ObservableProperty] private Assignment? _assignment;
    [ObservableProperty] private ReviewSubmission? _selectedSubmission;
    [ObservableProperty] private ReviewPage? _selectedPage;
    [ObservableProperty] private double _zoom = 1;
    [ObservableProperty] private bool _showOnlyIssues;
    [ObservableProperty] private OcrPageResult? _boxResult;
    private Guid? _boxPageId;
    [ObservableProperty] private string? _boxTarget;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private string _summary = "";

    /// <summary>전문을 원본과 나란히 크게 펼쳐 본다(평소에는 접어 둔다).</summary>
    [ObservableProperty] private bool _isFullTextOpen;

    /// <summary>원본 위 왼쪽 끌기로 박스를 그려 다시 읽는다(끄면 끌어서 확대한 원본을 옮긴다).</summary>
    [ObservableProperty] private bool _boxMode;

    public ReviewViewModel(SubmissionOverview overview, ReviewRepository reviews, OcrRepository ocr, OcrRunner runner,
        FileArchiver archiver, IFileDialogService dialogs, string workRoot)
    {
        _overview = overview;
        _reviews = reviews;
        _ocr = ocr;
        _runner = runner;
        _archiver = archiver;
        _dialogs = dialogs;
        _workRoot = workRoot;
    }

    private bool CanOpenFullText() => SelectedPage is not null;

    [RelayCommand(CanExecute = nameof(CanOpenFullText))]
    private void OpenFullText() => IsFullTextOpen = true;

    [RelayCommand]
    private void CloseFullText() => IsFullTextOpen = false;

    public IReadOnlyList<string> BoxTargets => SelectedPage?.Items.Select(i => i.Label).Prepend("(전문 끝에 덧붙이기)").ToList() ?? [];

    partial void OnAssignmentChanged(Assignment? value) => Refresh();

    partial void OnShowOnlyIssuesChanged(bool value) => ApplyFilter(SelectedSubmission?.Info.FirstPageId);

    partial void OnSelectedSubmissionChanged(ReviewSubmission? value)
    {
        var keep = SelectedPage?.Number;
        Pages.Clear();
        BoxResult = null;
        if (value is null) return;
        var editsByPage = value.Info.Edits.GroupBy(e => e.PageId).ToDictionary(g => g.Key, g => g.ToDictionary(e => e.Label, e => e.Text));
        for (var i = 0; i < value.Info.Group.Pages.Count; i++)
        {
            var page = value.Info.Group.Pages[i];
            value.Info.Results.TryGetValue(page.Id, out var result);
            var edits = editsByPage.GetValueOrDefault(page.Id) ?? [];
            var ocrFull = result?.Result.FullText ?? "";
            var rp = new ReviewPage { Page = page, Number = i + 1, Result = result, OcrFullText = ocrFull };
            rp.FullText = edits.TryGetValue(ReviewRepository.FullTextLabel, out var ft) ? ft : ocrFull;
            foreach (var item in result?.Result.Items ?? [])
                rp.Items.Add(new ReviewItem { Label = item.Label, OcrText = item.Text, Illegible = item.Illegible, Text = edits.GetValueOrDefault(item.Label) ?? item.Text });
            foreach (var label in value.Info.UnreadLabels(page.Id))
                rp.Items.Add(new ReviewItem { Label = label, OcrText = "", Illegible = false, NotRead = true, Text = edits.GetValueOrDefault(label) ?? "" });
            Pages.Add(rp);
        }
        SelectedPage = Pages.FirstOrDefault(p => p.Number == keep) ?? Pages.FirstOrDefault();
    }

    partial void OnSelectedPageChanged(ReviewPage? value)
    {
        BoxResult = null;
        if (value is null) IsFullTextOpen = false;
        OpenFullTextCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(BoxTargets));
    }

    public void Refresh()
    {
        var keep = SelectedSubmission?.Info.FirstPageId;
        if (Assignment is Assignment a)
        {
            var infos = _overview.Load(a);
            var moving = SubmissionOverview.PlanArchive(a, AssignmentFolders.For(_workRoot, a), infos).Select(m => m.PageId).ToHashSet();
            _all = infos.Select(i => new ReviewSubmission(i, i.Group.Pages.Any(p => moving.Contains(p.Id)))).ToList();
        }
        else _all = [];
        Summary = Assignment is null ? "" :
            $"제출 건 {_all.Count} · 처리됨 {_all.Count(s => s.Info.Verdict.Folder == ArchiveFolder.Done)} · 분류안됨 {_all.Count(s => s.Info.Verdict.Folder == ArchiveFolder.Unsorted)} · 처리전 {_all.Count(s => s.Info.Verdict.Folder == ArchiveFolder.Pending)}";
        ApplyFilter(keep);
    }

    private void ApplyFilter(Guid? keep)
    {
        Submissions.Clear();
        foreach (var s in _all.Where(s => !ShowOnlyIssues || s.HasIssue)) Submissions.Add(s);
        SelectedSubmission = Submissions.FirstOrDefault(s => s.Info.FirstPageId == keep) ?? Submissions.FirstOrDefault();
    }

    [RelayCommand]
    private void SaveEdits()
    {
        if (SelectedPage is not ReviewPage p || p.Result is null) return;
        foreach (var item in p.Items)
            _reviews.Save(p.Page.Id, item.Label, item.IsEdited ? item.Text : null);
        _reviews.Save(p.Page.Id, ReviewRepository.FullTextLabel, p.FullTextEdited ? p.FullText : null);
        StatusMessage = "고친 답안을 저장했습니다.";
        var page = p.Number;
        Refresh();
        SelectedPage = Pages.FirstOrDefault(x => x.Number == page);
    }

    [RelayCommand]
    private void RevertEdits()
    {
        if (SelectedPage is not ReviewPage p) return;
        foreach (var item in p.Items) item.Text = item.OcrText;
        p.FullText = p.OcrFullText;
    }

    /// <summary>원본에서 끈 영역을 그 쪽 결과를 만든 실행 설정으로 다시 읽는다(제거본의 같은 영역).</summary>
    public async Task RecognizeBoxAsync(NormalizedRect rect)
    {
        Problem = null;
        if (Assignment is not Assignment a || SelectedPage is not ReviewPage p) return;
        if (p.Result is null || _ocr.GetRun(p.Result.RunId) is not OcrRun run)
        {
            Problem = "이 쪽에는 OCR 결과가 없어 박스 재인식에 쓸 엔진 설정이 없습니다. 먼저 답안 OCR을 실행하세요.";
            return;
        }
        IsBusy = true;
        var pageId = p.Page.Id;
        try
        {
            var outcome = await Task.Run(() => _runner.RecognizeBoxAsync(run, a, pageId, rect, CancellationToken.None));
            if (SelectedPage?.Page.Id != pageId)
            {
                StatusMessage = "박스 재인식이 끝났지만 다른 쪽으로 옮겨 결과를 버렸습니다.";
                return;
            }
            if (outcome.Succeeded)
            {
                _boxPageId = pageId;
                BoxResult = outcome.Result;
                BoxTarget = BoxTargets.FirstOrDefault();
                StatusMessage = "박스 영역을 다시 읽었습니다. 적용할 문항을 고르세요.";
            }
            else Problem = outcome.Failure!.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ApplyBox()
    {
        if (BoxResult is null || SelectedPage is not ReviewPage p || _boxPageId != p.Page.Id) return;
        // 박스 안에서 고른 문항을 읽었으면 그 답만, 아니면 읽은 답을 모두 쓴다.
        var same = BoxResult.Items.Where(i => i.Source.Trim() == BoxTarget?.Trim()).ToList();
        var read = same.Count > 0 ? same : BoxResult.Items;
        // 다른 이름으로 읽은 답을 고른 문항에 넣을 때는 먼저 묻는다.
        if (same.Count == 0 && BoxResult.Items.Count > 0 && p.Items.Any(i => i.Label == BoxTarget)
            && !_dialogs.Confirm("박스 결과 적용", $"박스에서 읽은 문항({string.Join(", ", BoxResult.Items.Select(i => i.Label))})이 고른 문항({BoxTarget})과 다릅니다. 읽은 답을 고른 문항에 넣을까요?"))
            return;
        var text = read.Count > 0 ? string.Join("\n", read.Select(i => i.Text)) : BoxResult.FullText;
        var item = p.Items.FirstOrDefault(i => i.Label == BoxTarget);
        if (item is not null) item.Text = text;
        else p.FullText = p.FullText.Length == 0 ? BoxResult.FullText : p.FullText + "\n" + BoxResult.FullText;
        BoxResult = null;
        StatusMessage = "박스 결과를 적용했습니다. ‘수정 저장’을 눌러 저장하세요.";
    }

    [RelayCommand]
    private void DiscardBox() => BoxResult = null;

    /// <summary>같은 학생의 이전 제출본(또는 현재 제출본)으로 이동한다.</summary>
    [RelayCommand]
    private void OpenOtherSubmission()
    {
        if (SelectedSubmission?.Info.Student is not { } s) return;
        var same = _all.Where(x => x.Info.Student?.StudentId == s.StudentId).ToList();
        if (same.Count < 2)
        {
            StatusMessage = "이 학생의 다른 제출본이 없습니다.";
            return;
        }
        var next = same[(same.IndexOf(SelectedSubmission) + 1) % same.Count];
        if (!Submissions.Contains(next)) ShowOnlyIssues = false;
        SelectedSubmission = Submissions.FirstOrDefault(x => x.Info.FirstPageId == next.Info.FirstPageId);
    }

    /// <summary>제출 건마다 처리전·처리됨·분류안됨으로 작업 사본을 옮긴다.</summary>
    [RelayCommand]
    private void Archive()
    {
        if (Assignment is Assignment a) ArchiveFor(a);
    }

    /// <summary>지정한 과제의 작업 사본을 정리한다(OCR 실행 뒤·정정 적용 뒤 자동으로도 부른다).</summary>
    public void ArchiveFor(Assignment a)
    {
        try
        {
            var infos = _overview.Load(a);
            var moves = SubmissionOverview.PlanArchive(a, AssignmentFolders.For(_workRoot, a), infos);
            if (moves.Count == 0)
            {
                StatusMessage = "옮길 파일이 없습니다. 폴더 정리가 최신 상태입니다.";
                return;
            }
            var report = _archiver.Execute(moves);
            StatusMessage = $"작업 사본 {report.Moved}개를 정리했습니다." + (report.Problems.Count > 0 ? $" 옮기지 못한 파일 {report.Problems.Count}개." : "");
            Problem = report.Problems.Count > 0 ? string.Join("\n", report.Problems) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Problem = "파일 정리 중 오류: " + ex.Message;
        }
        if (Assignment?.Id == a.Id) Refresh();
        Archived?.Invoke(a);
    }

    /// <summary>끝나지 않은 파일 이동을 마무리한다(앱 시작 때와 과제 삭제 전).</summary>
    public void RecoverMoves()
    {
        try
        {
            var report = _archiver.Recover();
            if (report.Problems.Count > 0) Problem = string.Join("\n", report.Problems);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            Problem = "파일 정리 복구 중 오류: " + ex.Message;
        }
    }

    /// <summary>작업 사본을 정리한 뒤(경로가 바뀌었을 수 있음).</summary>
    public event Action<Assignment>? Archived;

    [RelayCommand]
    private void OpenFolder(string? which)
    {
        if (Assignment is not Assignment a) return;
        var paths = AssignmentFolders.For(_workRoot, a);
        _dialogs.OpenFolder(which switch { "done" => paths.Done, "unsorted" => paths.Unsorted, _ => paths.Pending });
    }
}
