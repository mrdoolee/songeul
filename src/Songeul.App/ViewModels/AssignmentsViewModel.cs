using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Songeul.App.Services;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.ViewModels;

public sealed partial class ClassChoice(string label) : ObservableObject
{
    public string Label { get; } = label;
    [ObservableProperty] private bool _selected;
}

public sealed partial class TargetChoice(RosterEntry entry, bool included) : ObservableObject
{
    public RosterEntry Entry { get; } = entry;
    [ObservableProperty] private bool _included = included;
}

/// <summary>편집 중인 문항 한 줄.</summary>
public sealed partial class QuestionItem : ObservableObject
{
    [ObservableProperty] private string _label = "";
    [ObservableProperty] private string? _rule;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ObservedLabel))]
    private string? _common;

    /// <summary>이 문항을 누적 관찰 문항(Common)에 이어 붙인다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ObservedLabel))]
    private bool _isObserved;

    public string ObservedLabel => ToSpec().Common is string c ? $"‘{c}’에 이어 붙임" : "이어 붙이지 않음";

    /// <summary>학습지 위 문항 자리(끌어서 지정). 없으면 위치를 알리지 않는다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArea), nameof(AreaLabel))]
    private QuestionArea? _area;

    public bool HasArea => Area is not null;
    public string AreaLabel => Area is QuestionArea a ? $"{a.PageIndex + 1}쪽 자리 지정함" : "자리 없음";

    partial void OnIsObservedChanged(bool value)
    {
        // 처음 이어 붙이면 문항 이름을 그대로 누적 관찰 문항 이름으로 제안한다.
        if (value && string.IsNullOrWhiteSpace(Common)) Common = Label.Trim();
    }

    /// <summary>저장할 문항. 누적 관찰을 끄면 이름을 적어 두었어도 이어 붙이지 않는다.</summary>
    public QuestionSpec ToSpec() => new(Label.Trim(), string.IsNullOrWhiteSpace(Rule) ? null : Rule.Trim(),
        IsObserved && !string.IsNullOrWhiteSpace(Common) ? Common.Trim() : null, Area);

    public static QuestionItem From(QuestionSpec q)
        => new() { Label = q.Label, Rule = q.Rule, Common = q.Common, IsObserved = q.Common is not null, Area = q.Area };

    /// <summary>앱이 붙인 임시 이름("3번")을 가진 새 문항. 저장하기 전에는 자리 맨 윗줄을 읽어 이름을 바꿀 수 있다.</summary>
    public static QuestionItem Generated(string label, QuestionArea? area = null)
    {
        var item = new QuestionItem { Area = area };
        item.SetLabelInternally(label);
        item.HasGeneratedLabel = true;
        return item;
    }

    /// <summary>
    /// 이름을 앱이 붙였고 아직 저장하지 않았다(교사가 적거나 저장한 이름은 자동으로 바꾸지 않는다 —
    /// 이미 쓴 OCR 결과·누적이 문항 이름으로 이어져 있기 때문이다).
    /// </summary>
    public bool HasGeneratedLabel { get; internal set; }

    /// <summary>
    /// 스캔에서 읽은 제목을 교사가 아직 확인하지 않았다(학생 정보가 섞였을 수 있어 확인 전에는 저장하지 않는다).
    /// 스캔에서 읽은 이름은 고쳐도 다시 확인해야 한다(공백만 바꿔 넘어가지 않게). ‘확인’을 눌러야 풀린다.
    /// </summary>
    [ObservableProperty] private bool _titleNeedsCheck;

    /// <summary>이름이 스캔에서 읽은 글에서 왔다.</summary>
    private bool _fromScan;

    /// <summary>제목 읽기 차례. 자리·이름이 바뀌거나 저장하면 늘려 앞서 시작한 읽기 결과를 버린다.</summary>
    internal int ReadVersion { get; set; }

    private bool _settingLabel;

    private void SetLabelInternally(string label)
    {
        _settingLabel = true;
        try
        {
            Label = label;
        }
        finally
        {
            _settingLabel = false;
        }
    }

    /// <summary>스캔에서 읽은 제목으로 이름을 바꾸고 교사 확인을 기다린다.</summary>
    internal void ApplyReadTitle(string title)
    {
        SetLabelInternally(title);
        _fromScan = true;
        TitleNeedsCheck = true;
    }

    partial void OnLabelChanged(string value)
    {
        if (_settingLabel) return;
        // 교사가 고친 이름은 진행 중인 제목 읽기가 덮어쓰지 않게 한다.
        // 스캔에서 온 이름이면 고친 뒤에도 마지막 글을 ‘확인’해야 저장한다(확인한 뒤 고쳐도 다시 확인).
        HasGeneratedLabel = false;
        TitleNeedsCheck = _fromScan;
        ReadVersion++;
    }

    partial void OnAreaChanged(QuestionArea? value) => ReadVersion++;

    [RelayCommand]
    private void ConfirmTitle() => TitleNeedsCheck = false;
}

/// <summary>저장 전 확인에 보이는 기준 제출 건의 한 쪽.</summary>
public sealed record SamplePage(int PageIndex, string? ImagePath)
{
    public string Title => $"{PageIndex + 1}쪽";
}

public sealed record RegionItem(RegionKind Kind, int PageIndex, NormalizedRect Rect)
{
    public string KindLabel => RegionLabels.For(Kind);
    public int PageNumber => PageIndex + 1;
}

/// <summary>영역 맞춤 확인에 쓰는 한 칸: 제출 건과 지금 고른 쪽의 이미지.</summary>
public sealed record OverlayItem(SubmissionView Submission, string? ImagePath)
{
    public int Index => Submission.Index;
}

public static class RegionLabels
{
    public static string For(RegionKind kind) => kind switch
    {
        RegionKind.StudentNumber => "학번",
        RegionKind.Grade => "학년",
        RegionKind.ClassNo => "반",
        RegionKind.Number => "번호",
        RegionKind.Name => "이름",
        RegionKind.Privacy => "개인정보(지울 영역)",
        _ => kind.ToString(),
    };
}

public sealed record RegionKindOption(RegionKind Kind)
{
    public string Label => RegionLabels.For(Kind);
}

/// <summary>픽셀 드래그 영역을 쪽 비율 좌표로 바꾼다.</summary>
public static class RegionGeometry
{
    /// <summary>거꾸로 끈 사각형을 바로잡고 이미지 밖은 잘라낸다. 넓이가 없으면 null.</summary>
    public static NormalizedRect? ToNormalized(double x, double y, double width, double height, double imageWidth, double imageHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0) return null;
        var left = Math.Clamp(Math.Min(x, x + width), 0, imageWidth);
        var right = Math.Clamp(Math.Max(x, x + width), 0, imageWidth);
        var top = Math.Clamp(Math.Min(y, y + height), 0, imageHeight);
        var bottom = Math.Clamp(Math.Max(y, y + height), 0, imageHeight);
        if (right - left < 1e-9 || bottom - top < 1e-9) return null;
        return new NormalizedRect(left / imageWidth, top / imageHeight, (right - left) / imageWidth, (bottom - top) / imageHeight);
    }
}

/// <summary>
/// 과제 목록·설정(대상 학급·배정일·쪽수·고정 학년)·대상 학생(‘과제 만들기’ 화면)과
/// 가져온 스캔 위에 그리는 영역·문항(‘영역 · 문항’ 화면). 두 화면이 같은 편집 상태를 쓴다.
/// </summary>
public sealed partial class AssignmentsViewModel : ObservableObject
{
    private const string ImageFilter = "스캔 이미지 (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png";

    private readonly AssignmentRepository _assignments;
    private readonly RosterRepository _roster;
    private readonly IFileDialogService _dialogs;
    private readonly string _workRoot;

    public ObservableCollection<Assignment> Assignments { get; } = [];
    public ObservableCollection<ClassChoice> Classes { get; } = [];
    public ObservableCollection<RegionItem> Regions { get; } = [];
    public ObservableCollection<TargetChoice> Targets { get; } = [];
    public ObservableCollection<QuestionItem> Questions { get; } = [];

    /// <summary>이 학기 과제들에 저장한 누적 관찰 문항 이름(드롭다운으로 이어 붙인다).</summary>
    public ObservableCollection<string> ObservationNames { get; } = [];

    /// <summary>저장 전 확인에 보일 기준 제출 건의 쪽들.</summary>
    public ObservableCollection<SamplePage> SamplePages { get; } = [];

    /// <summary>고른 과제에 가져온 스캔의 제출 건(영역을 그릴 기준 쪽과 맞춤 확인용).</summary>
    public ObservableCollection<SubmissionView> ScanSubmissions { get; } = [];

    /// <summary>영역 맞춤 확인 칸을 한 줄에 몇 개씩 묶은 것(줄 단위로 가상화한다).</summary>
    public ObservableCollection<IReadOnlyList<OverlayItem>> OverlayRows { get; } = [];


    /// <summary>과제 만들기에서 고르는 학생당 쪽수.</summary>
    public IReadOnlyList<int> PagesOptions { get; } = Enumerable.Range(1, AssignmentSettings.MaxPagesPerSubmission).ToList();

    /// <summary>영역 · 문항 화면에서 고르는 쪽(1쪽부터 고른 과제의 학생당 쪽수까지).</summary>
    public IReadOnlyList<int> PageChoices => Enumerable.Range(1, Selected?.Settings.PagesPerSubmission ?? PagesPerSubmission).ToList();
    public IReadOnlyList<RegionKindOption> RegionKinds { get; } = Enum.GetValues<RegionKind>().Select(k => new RegionKindOption(k)).ToList();

    [ObservableProperty] private Term? _term;
    [ObservableProperty] private Assignment? _selected;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private DateTime _assignedOn = DateTime.Today;
    [ObservableProperty] private int _pagesPerSubmission = 1;
    [ObservableProperty] private int? _fixedGrade;
    [ObservableProperty] private string? _referenceImagePath;
    [ObservableProperty] private RegionKindOption? _currentRegionKind;
    [ObservableProperty] private int _currentPageIndex;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private string? _statusMessage;

    /// <summary>영역을 그릴 기준 제출 건. 고르면 그 제출 건의 현재 쪽이 기준 이미지가 된다.</summary>
    [ObservableProperty] private SubmissionView? _referenceSubmission;

    /// <summary>영역 맞춤 확인에서 개인정보 영역을 지운 모습으로 보인다.</summary>
    [ObservableProperty] private bool _showRedacted;

    /// <summary>다음에 끌어서 그리는 자리를 이 문항에 정한다(없으면 새 문항을 만든다).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AreaTargetLabel))]
    private QuestionItem? _areaTarget;

    public string? AreaTargetLabel => AreaTarget is QuestionItem q ? $"‘{q.Label}’ 문항의 자리를 이미지 위에 끌어서 그리세요." : null;

    /// <summary>문항 자리 맨 윗줄(문항 제목)을 PC 안에서 읽는다(이미지 경로, 자리). 없으면 제목을 읽지 않는다.</summary>
    private readonly Func<string, NormalizedRect, string?>? _readTitle;

    /// <summary>진행 중인 문항 제목 읽기(테스트에서 기다린다).</summary>
    public Task? PendingTitleRead { get; private set; }

    /// <summary>파일에서 직접 고른 기준 이미지를 쓰는 중(제출 건을 바꿔도 덮어쓰지 않는다).</summary>
    private bool _referenceFromFile;

    /// <summary>스캔 목록을 다시 불러오는 중(기준 제출 건이 바뀌어도 파일 선택을 지우지 않는다).</summary>
    private bool _refreshing;

    /// <summary>영역 맞춤 확인 한 줄의 칸 수(화면 너비에 맞춘다).</summary>
    [ObservableProperty] private int _overlayColumns = 4;

    /// <summary>과제를 불러오는 동안에는 학급·배정일 변경으로 대상 학생 목록을 다시 만들지 않는다.</summary>
    private bool _loading;

    /// <summary>이 과제로 다른 화면에서 작업 중이면 그 이유(삭제를 막는다).</summary>
    public Func<Assignment, string?>? BusyReason { get; set; }

    /// <summary>과제를 지우기 직전(미뤄 둔 작업을 버리게).</summary>
    public event Action<Assignment>? Deleting;

    /// <summary>과제를 앱에서 지운 뒤(학생 조회 시트에서도 지우게).</summary>
    public event Action<Assignment>? Deleted;

    /// <summary>끝나지 않은 파일 이동을 마무리한다(삭제할 작업 사본 경로를 확정하려고).</summary>
    public Action? RecoverMoves { get; set; }

    public int IncludedCount => Targets.Count(t => t.Included);

    public AssignmentsViewModel(AssignmentRepository assignments, RosterRepository roster, IFileDialogService dialogs, string workRoot,
        Func<string, NormalizedRect, string?>? readTitle = null)
    {
        _assignments = assignments;
        _roster = roster;
        _dialogs = dialogs;
        _workRoot = workRoot;
        _readTitle = readTitle;
        Assignments.CollectionChanged += (_, _) => RefreshObservationNames();
        CurrentRegionKind = RegionKinds[0];
        Targets.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IncludedCount));
        Regions.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasPrivacyRegion));
            OnPropertyChanged(nameof(HasUnsavedRegions));
        };
        Questions.CollectionChanged += (_, e) =>
        {
            foreach (var q in e.NewItems?.OfType<QuestionItem>() ?? [])
                q.PropertyChanged += (_, _) => OnPropertyChanged(nameof(HasUnsavedRegions));
            if (AreaTarget is not null && !Questions.Contains(AreaTarget)) AreaTarget = null;
            OnPropertyChanged(nameof(HasUnsavedRegions));
        };
    }

    /// <summary>
    /// 저장한 과제와 영역·문항이 다르다(‘영역 · 문항’ 화면에서 그렸지만 아직 저장하지 않음).
    /// 학생 연결·OCR은 저장한 설정을 쓰므로 경고한다.
    /// </summary>
    public bool HasUnsavedRegions
    {
        get
        {
            if (Selected is not Assignment a) return false;
            var regions = Regions.Select(r => new Region(r.Kind, r.PageIndex, r.Rect));
            var questions = Questions.Select(q => q.ToSpec());
            return !regions.SequenceEqual(a.Settings.Regions) || !questions.SequenceEqual(a.Settings.Questions);
        }
    }

    /// <summary>개인정보(지울) 영역을 하나 이상 그렸다.</summary>
    public bool HasPrivacyRegion => Regions.Any(r => r.Kind == RegionKind.Privacy);

    /// <summary>
    /// 고른 과제의 스캔 제출 건을 다시 불러온다(가져오기·파일 정리 뒤, 영역 화면에 들어올 때).
    /// 보던 기준 제출 건은 같은 번호로 유지한다.
    /// </summary>
    public void RefreshScans()
    {
        // 다시 묶여도 보던 쪽을 그대로 보도록 그 쪽 ID로 찾고, 없으면 같은 번호로 찾는다.
        var keepPage = ReferenceSubmission?.Pages.ElementAtOrDefault(CurrentPageIndex)?.Id;
        var keepIndex = ReferenceSubmission?.Index;
        ScanSubmissions.Clear();
        if (Selected is Assignment a)
        {
            var groups = PageGrouper.Group(_assignments.Pages(a.Id), a.Settings.PagesPerSubmission);
            for (var i = 0; i < groups.Count; i++)
                ScanSubmissions.Add(new SubmissionView(i + 1, groups[i].Pages, groups[i].Warning) { Key = groups[i].Key });
        }
        var next = ScanSubmissions.FirstOrDefault(x => keepPage is not null && x.Pages.Any(p => p.Id == keepPage))
                   ?? ScanSubmissions.FirstOrDefault(x => x.Index == keepIndex)
                   ?? ScanSubmissions.FirstOrDefault();
        _refreshing = true;
        try
        {
            if (ReferenceEquals(next, ReferenceSubmission)) UpdateReferenceImage();
            else ReferenceSubmission = next;
            // 보던 쪽이 다른 자리(예: 다른 제출 건의 2쪽)로 옮겨졌으면 그 쪽 번호로 맞춘다.
            // 영역은 저장한 쪽수 안에서만 그릴 수 있으므로 그 범위를 넘는 자리면 옮기지 않는다.
            var pages = Selected?.Settings.PagesPerSubmission ?? AssignmentSettings.MaxPagesPerSubmission;
            if (keepPage is not null && next?.Pages.ToList().FindIndex(p => p.Id == keepPage) is int at and >= 0
                && at != CurrentPageIndex && at < pages)
                CurrentPageIndex = at;
            else if (CurrentPageIndex >= pages || CurrentPageIndex < 0)
                CurrentPageIndex = 0;
        }
        finally
        {
            _refreshing = false;
        }
        RebuildOverlay();
        UpdateSamplePages();
        PreviousReferenceCommand.NotifyCanExecuteChanged();
        NextReferenceCommand.NotifyCanExecuteChanged();
    }

    partial void OnReferenceImagePathChanged(string? value) => UpdateSamplePages();

    /// <summary>
    /// 저장 전 확인에 보일 쪽: 기준 제출 건의 저장한 쪽수만큼(파일에서 고른 기준 이미지면 그 한 쪽).
    /// </summary>
    private void UpdateSamplePages()
    {
        SamplePages.Clear();
        if (_referenceFromFile || ReferenceSubmission is null)
        {
            if (ReferenceImagePath is not null) SamplePages.Add(new SamplePage(CurrentPageIndex, ReferenceImagePath));
            return;
        }
        var pages = Selected?.Settings.PagesPerSubmission ?? PagesPerSubmission;
        for (var i = 0; i < pages; i++)
            SamplePages.Add(new SamplePage(i, ReferenceSubmission.Pages.ElementAtOrDefault(i)?.WorkingPath));
    }

    /// <summary>이 학기 과제들에 저장한 누적 관찰 문항 이름을 모은다.</summary>
    private void RefreshObservationNames()
    {
        var names = Assignments.SelectMany(a => a.Settings.Questions).Select(q => q.Common).OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        // 목록을 비우면 그 이름을 고른 드롭다운 글자도 지워지므로, 지금 문항이 쓰는 이름은 남기고 바뀐 것만 넣고 뺀다.
        var inUse = Questions.Select(q => q.Common).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var gone in ObservationNames.Where(n => !names.Contains(n) && !inUse.Contains(n)).ToList())
            ObservationNames.Remove(gone);
        foreach (var name in names.Where(n => !ObservationNames.Contains(n)).Order(StringComparer.CurrentCulture))
        {
            var at = 0;
            while (at < ObservationNames.Count && StringComparer.CurrentCulture.Compare(ObservationNames[at], name) < 0) at++;
            ObservationNames.Insert(at, name);
        }
    }

    partial void OnReferenceSubmissionChanged(SubmissionView? value)
    {
        // 교사가 제출 건을 고르면 파일에서 고른 기준 이미지 대신 그 제출 건을 쓴다. 다시 불러올 때는 그대로 둔다.
        if (value is not null && !_refreshing) _referenceFromFile = false;
        UpdateReferenceImage();
        PreviousReferenceCommand.NotifyCanExecuteChanged();
        NextReferenceCommand.NotifyCanExecuteChanged();
    }

    partial void OnCurrentPageIndexChanged(int value)
    {
        UpdateReferenceImage();
        RebuildOverlay();
        // 파일에서 고른 기준 이미지는 쪽을 바꿔도 경로가 같으므로 따로 다시 만든다.
        UpdateSamplePages();
    }

    private void UpdateReferenceImage()
    {
        if (_referenceFromFile) return;
        ReferenceImagePath = ReferenceSubmission?.Pages.ElementAtOrDefault(CurrentPageIndex)?.WorkingPath;
    }

    private void RebuildOverlay()
    {
        OverlayRows.Clear();
        var items = ScanSubmissions.Select(x => new OverlayItem(x, x.Pages.ElementAtOrDefault(CurrentPageIndex)?.WorkingPath)).ToList();
        var columns = Math.Max(1, OverlayColumns);
        for (var i = 0; i < items.Count; i += columns)
            OverlayRows.Add(items.Skip(i).Take(columns).ToList());
    }

    partial void OnOverlayColumnsChanged(int value) => RebuildOverlay();

    private bool CanPreviousReference() => ReferenceSubmission is not null && ScanSubmissions.IndexOf(ReferenceSubmission) > 0;
    private bool CanNextReference() => ReferenceSubmission is not null && ScanSubmissions.IndexOf(ReferenceSubmission) < ScanSubmissions.Count - 1;

    /// <summary>기준 이미지를 앞 제출 건으로 바꾼다(영역이 다른 학생 쪽에도 맞는지 넘겨 보며 확인).</summary>
    [RelayCommand(CanExecute = nameof(CanPreviousReference))]
    private void PreviousReference()
    {
        if (ReferenceSubmission is not null && ScanSubmissions.IndexOf(ReferenceSubmission) is var i and > 0) ReferenceSubmission = ScanSubmissions[i - 1];
    }

    [RelayCommand(CanExecute = nameof(CanNextReference))]
    private void NextReference()
    {
        if (ReferenceSubmission is not null && ScanSubmissions.IndexOf(ReferenceSubmission) is var i and >= 0 && i < ScanSubmissions.Count - 1)
            ReferenceSubmission = ScanSubmissions[i + 1];
    }

    /// <summary>맞춤 확인에서 고른 제출 건을 기준 이미지로 연다.</summary>
    [RelayCommand]
    private void UseAsReference(OverlayItem? item)
    {
        if (item is null) return;
        _referenceFromFile = false;
        if (ReferenceEquals(ReferenceSubmission, item.Submission)) UpdateReferenceImage();
        else ReferenceSubmission = item.Submission;
    }

    public string WorkRoot => _workRoot;

    partial void OnTermChanged(Term? value)
    {
        Classes.Clear();
        RefreshClasses();
        ReloadList(null);
        ResetDraft();
    }

    /// <summary>현재 학기 명단의 학급으로 학급 목록을 다시 만든다. 고른 학급은 유지한다.</summary>
    public void RefreshClasses()
    {
        var selected = Classes.Where(c => c.Selected).Select(c => c.Label).ToHashSet(StringComparer.Ordinal);
        Classes.Clear();
        if (Term is null) return;
        foreach (var label in _roster.Load(Term).Select(e => e.ClassLabel).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var choice = new ClassChoice(label) { Selected = selected.Contains(label) };
            choice.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ClassChoice.Selected)) RebuildTargets();
            };
            Classes.Add(choice);
        }
        // 명단이 바뀌었으면 대상 학생 목록도 지금 명단으로 다시 만든다(체크 상태는 유지, 지운 학생은 빠진다).
        RebuildTargets();
    }

    partial void OnAssignedOnChanged(DateTime value)
    {
        // 새 과제는 배정일에 재학 중인 학생으로 기본 대상을 다시 정한다. 저장된 과제는 고른 대상을 그대로 둔다.
        if (Selected is null) RebuildTargets(resetDefaults: true);
    }

    /// <summary>
    /// 고른 학급의 학생으로 대상 학생 목록을 다시 만든다. 이미 목록에 있던 학생은 체크 상태를 유지하고,
    /// 새로 들어온 학생은 배정일에 재학 중이면 체크한다. 학급을 빼면 그 학급 학생도 목록에서 빠진다.
    /// </summary>
    private void RebuildTargets(bool resetDefaults = false)
    {
        if (_loading || Term is null) return;
        var classes = Classes.Where(c => c.Selected).Select(c => c.Label).ToList();
        var roster = _roster.Load(Term);
        var eligible = AssignmentTargets.Select(roster, classes, DateOnly.FromDateTime(AssignedOn), _roster.LoadAllEvents(Term))
            .Select(e => e.StudentId).ToHashSet();
        var before = Targets.ToDictionary(t => t.Entry.StudentId, t => t.Included);
        var set = classes.ToHashSet(StringComparer.Ordinal);
        // 저장된 과제의 대상 중 지금 반이 저장 당시 학급 밖인 학생(반을 옮긴 학생)은 학급을 바꿔도 남긴다.
        var keptOutside = Selected is Assignment saved
            ? _assignments.Targets(saved.Id).Where(id => roster.Any(e => e.StudentId == id && !saved.ClassLabels.Contains(e.ClassLabel))).ToHashSet()
            : [];
        var entries = roster
            .Where(e => set.Contains(e.ClassLabel) || keptOutside.Contains(e.StudentId))
            .OrderBy(e => e.ClassLabel, StringComparer.Ordinal).ThenBy(e => e.Number).ThenBy(e => e.StudentNumber, StringComparer.Ordinal)
            .ToList();
        Targets.Clear();
        foreach (var e in entries)
            AddTarget(e, !resetDefaults && before.TryGetValue(e.StudentId, out var was) ? was : eligible.Contains(e.StudentId));
    }

    private void AddTarget(RosterEntry entry, bool included)
    {
        var t = new TargetChoice(entry, included);
        t.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TargetChoice.Included)) OnPropertyChanged(nameof(IncludedCount));
        };
        Targets.Add(t);
    }

    [RelayCommand]
    private void IncludeAllTargets()
    {
        foreach (var t in Targets) t.Included = true;
    }

    [RelayCommand]
    private void ExcludeAllTargets()
    {
        foreach (var t in Targets) t.Included = false;
    }

    [RelayCommand]
    private void SelectAllClasses()
    {
        _loading = true;
        foreach (var c in Classes) c.Selected = true;
        _loading = false;
        RebuildTargets();
    }

    [RelayCommand]
    private void ClearAllClasses()
    {
        _loading = true;
        foreach (var c in Classes) c.Selected = false;
        _loading = false;
        RebuildTargets();
    }

    private bool CanDelete() => Selected is not null;

    /// <summary>
    /// 고른 과제를 지운다: 스캔 묶음·학생 연결·제거본·OCR 결과·답 수정 기록을 지우고, 작업 폴더(사본)는 휴지통으로 옮긴다.
    /// 가져온 원본 파일은 건드리지 않는다.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        if (Selected is not Assignment a) return;
        if (BusyReason?.Invoke(a) is string busy)
        {
            Problem = busy;
            return;
        }
        var paths = AssignmentFolders.For(_workRoot, a);
        var message = $"과제 ‘{a.Name}’을(를) 지울까요?\n\n"
                      + "· 이 과제의 스캔 묶음, 학생 연결, 개인정보 제거본, OCR 결과, 답 수정 기록이 함께 지워집니다.\n"
                      + $"· 앱이 만든 작업 사본(처리전·처리됨·분류안됨·제거본)은 휴지통으로 옮깁니다.\n   {paths.Root}\n"
                      + "· 처음 가져온 원본 스캔 파일과 폴더에 직접 넣은 다른 파일은 그대로 남습니다.\n"
                      + "· 학생 조회를 연결했다면 시트에 보낸 이 과제의 현황과 답도 지웁니다.";
        if (!_dialogs.Confirm("과제 삭제", message)) return;
        RecoverMoves?.Invoke();
        // 옮기다 멈추거나 실패한 사본은 그 경로에 다른 파일이 있을 수 있어 건드리지 않는다.
        var unverified = _assignments.UnverifiedCopies(a.Id);
        var files = _assignments.CreatedFiles(a.Id);
        Deleting?.Invoke(a);
        _assignments.Delete(a.Id);
        Deleted?.Invoke(a);
        var left = 0;
        foreach (var file in files.Where(File.Exists))
        {
            try
            {
                _dialogs.MoveToRecycleBin(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                left++;
            }
        }
        // 비어 버린 과제 폴더만 치운다(다른 파일이 있으면 그대로 둔다).
        foreach (var dir in new[] { paths.Pending, paths.Done, paths.Unsorted, Path.Combine(paths.Root, Infrastructure.Ocr.RedactionService.FolderName), paths.Root })
        {
            try
            {
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        ReloadList(null);
        ResetDraft();
        left += unverified;
        StatusMessage = left == 0
            ? $"과제 ‘{a.Name}’을(를) 지웠습니다."
            : $"과제 ‘{a.Name}’을(를) 지웠습니다. 확인하지 못했거나 옮기지 못한 작업 사본 {left}개는 남겨 두었으니 확인 후 직접 지우세요: {paths.Root}";
    }

    partial void OnPagesPerSubmissionChanged(int value) => OnPropertyChanged(nameof(PageChoices));

    partial void OnSelectedChanged(Assignment? value)
    {
        OnPropertyChanged(nameof(PickedAssignment));
        OnPropertyChanged(nameof(PageChoices));
        DeleteCommand.NotifyCanExecuteChanged();
        SaveRegionsCommand.NotifyCanExecuteChanged();
        CopyFromCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(HasUnsavedRegions));
        if (_replacing) return;
        // 과제를 바꾸면 그 과제의 첫 제출 건부터 본다.
        _referenceFromFile = false;
        ReferenceSubmission = null;
        RefreshScans();
        if (value is null) return;
        _loading = true;
        Name = value.Name;
        AssignedOn = value.AssignedOn.ToDateTime(TimeOnly.MinValue);
        PagesPerSubmission = value.Settings.PagesPerSubmission;
        FixedGrade = value.Settings.FixedGrade;
        foreach (var c in Classes) c.Selected = value.ClassLabels.Contains(c.Label);
        Regions.Clear();
        foreach (var r in value.Settings.Regions) Regions.Add(new RegionItem(r.Kind, r.PageIndex, r.Rect));
        LoadQuestions(value.Settings);
        LoadTargets(value);
        _loading = false;
        Problem = null;
    }

    public void AddRegion(RegionKind kind, int pageIndex, NormalizedRect rect) => Regions.Add(new RegionItem(kind, pageIndex, rect));

    /// <summary>영역 편집기에서 그린 픽셀 사각형을 현재 종류·쪽의 영역으로 추가한다.</summary>
    public void AddRegionFromPixels(double x, double y, double width, double height, double imageWidth, double imageHeight)
    {
        if (CurrentRegionKind is null) return;
        if (RegionGeometry.ToNormalized(x, y, width, height, imageWidth, imageHeight) is NormalizedRect rect)
            AddRegion(CurrentRegionKind.Kind, CurrentPageIndex, rect);
    }

    /// <summary>‘새 과제’·‘설정 복사해 새로’로 새 입력을 시작했다(화면이 기본 정보 · 대상 학생으로 넘어간다).</summary>
    public event Action? DraftStarted;

    /// <summary>새 과제 입력을 시작한다. 저장하지 않은 입력이 있으면 먼저 저장·버리기·머물기를 묻는다.</summary>
    [RelayCommand]
    private void New()
    {
        if (!ConfirmLeaveDrafts()) return;
        ResetDraft();
        DraftStarted?.Invoke();
    }

    private void ResetDraft()
    {
        _loading = true;
        Selected = null;
        Name = "";
        AssignedOn = DateTime.Today;
        PagesPerSubmission = 1;
        FixedGrade = null;
        foreach (var c in Classes) c.Selected = false;
        Regions.Clear();
        Questions.Clear();
        Targets.Clear();
        _loading = false;
        Problem = null;
    }

    private static bool CanCopyFrom(Assignment? source) => source is not null;

    /// <summary>고른 과제의 설정으로 새 과제 입력을 시작한다. 저장하지 않은 입력이 있으면 먼저 묻는다.</summary>
    [RelayCommand(CanExecute = nameof(CanCopyFrom))]
    private void CopyFrom(Assignment? source)
    {
        if (source is null || !ConfirmLeaveDrafts()) return;
        // 묻는 사이 저장했을 수 있으니 저장된 설정을 다시 읽어 복사한다(지워졌으면 하지 않는다).
        if (_assignments.Get(source.Id) is not Assignment saved) return;
        source = saved;
        _loading = true;
        Selected = null;
        Name = source.Name + " 복사";
        AssignedOn = DateTime.Today;
        PagesPerSubmission = source.Settings.PagesPerSubmission;
        FixedGrade = source.Settings.FixedGrade;
        foreach (var c in Classes) c.Selected = source.ClassLabels.Contains(c.Label);
        Regions.Clear();
        foreach (var r in source.Settings.Regions) Regions.Add(new RegionItem(r.Kind, r.PageIndex, r.Rect));
        LoadQuestions(source.Settings);
        Targets.Clear();
        _loading = false;
        // 대상 학생은 복사하지 않고 새 배정일 기준으로 다시 정한다.
        RebuildTargets(resetDefaults: true);
        Problem = null;
        DraftStarted?.Invoke();
    }

    [RelayCommand]
    private void AddQuestion() => Questions.Add(QuestionItem.Generated(NextQuestionLabel()));

    /// <summary>새 문항의 임시 이름("3번"). 이미 있는 이름은 피한다.</summary>
    private string NextQuestionLabel()
    {
        for (var n = Questions.Count + 1; ; n++)
            if (Questions.All(q => q.Label.Trim() != $"{n}번")) return $"{n}번";
    }

    [RelayCommand]
    private void RemoveQuestion(QuestionItem? item)
    {
        if (item is not null) Questions.Remove(item);
    }

    /// <summary>다음에 끌어서 그리는 자리를 이 문항에 정한다.</summary>
    [RelayCommand]
    private void DrawAreaFor(QuestionItem? item) => AreaTarget = item;

    [RelayCommand]
    private void CancelAreaTarget() => AreaTarget = null;

    [RelayCommand]
    private void ClearArea(QuestionItem? item)
    {
        if (item is not null) item.Area = null;
    }

    /// <summary>
    /// 문항 편집기에서 끈 픽셀 사각형을 문항 자리로 쓴다. 자리를 정할 문항을 골랐으면 그 문항에, 아니면 새 문항을 만든다.
    /// 이름이 아직 저장하지 않은 임시 이름이면 자리 맨 윗줄(문항 제목)을 PC 안에서 읽어 이름을 채운다(교사가 확인해야 저장된다).
    /// </summary>
    public void AddQuestionFromPixels(double x, double y, double width, double height, double imageWidth, double imageHeight)
    {
        if (RegionGeometry.ToNormalized(x, y, width, height, imageWidth, imageHeight) is not NormalizedRect rect) return;
        // 아주 작은 사각형은 클릭 실수로 본다.
        if (rect.Width < 0.02 || rect.Height < 0.01) return;
        var area = new QuestionArea(CurrentPageIndex, rect);
        var item = AreaTarget;
        AreaTarget = null;
        if (item is null)
        {
            item = QuestionItem.Generated(NextQuestionLabel(), area);
            Questions.Add(item);
        }
        else
        {
            item.Area = area;
        }
        if (item.HasGeneratedLabel && ReferenceImagePath is string path) PendingTitleRead = ReadTitleAsync(item, path, rect);
    }

    private async Task ReadTitleAsync(QuestionItem item, string path, NormalizedRect rect)
    {
        if (_readTitle is null) return;
        var version = ++item.ReadVersion;
        string? title;
        try
        {
            title = await Task.Run(() => _readTitle(path, rect));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException or InvalidDataException or System.Runtime.InteropServices.COMException
                                       or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
        {
            title = null;
        }
        // 그사이 자리를 다시 그렸거나, 이름을 고쳤거나, 저장했거나, 문항을 지웠으면 이 결과는 버린다.
        if (title is null || item.ReadVersion != version || !item.HasGeneratedLabel || !Questions.Contains(item)) return;
        var unique = title;
        for (var n = 2; Questions.Any(q => !ReferenceEquals(q, item) && q.Label.Trim() == unique); n++) unique = $"{title} ({n})";
        item.ApplyReadTitle(unique);
        StatusMessage = $"문항 제목을 ‘{unique}’(으)로 읽었습니다. 학생 이름 등이 섞이지 않았는지 확인하세요.";
    }

    private void LoadQuestions(AssignmentSettings settings)
    {
        AreaTarget = null;
        Questions.Clear();
        foreach (var q in settings.Questions) Questions.Add(QuestionItem.From(q));
        RefreshObservationNames();
    }

    [RelayCommand]
    private void RemoveRegion(RegionItem? item)
    {
        if (item is not null) Regions.Remove(item);
    }

    [RelayCommand]
    private void PickReferenceImage()
    {
        var path = _dialogs.PickOpenPath(ImageFilter);
        if (path is null) return;
        if (!CanDecodeImage(path))
        {
            StatusMessage = $"이미지를 열 수 없습니다: {Path.GetFileName(path)}";
            return;
        }
        _referenceFromFile = true;
        ReferenceImagePath = path;
    }

    private static bool CanDecodeImage(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(stream,
                System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            return decoder.Frames.Count > 0 && decoder.Frames[0].PixelWidth > 0;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or UnauthorizedAccessException
                                       or ArgumentException or InvalidOperationException or FileFormatException
                                       or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private bool CanSaveRegions() => Selected is not null;

    /// <summary>‘영역 · 문항’ 화면의 저장. 저장한 과제에만 쓴다(과제 이름·대상 학생도 함께 저장한다).</summary>
    [RelayCommand(CanExecute = nameof(CanSaveRegions))]
    private void SaveRegions()
    {
        if (Selected is not Assignment a) return;
        // 스캔은 저장한 쪽수로 묶여 있으므로 그 쪽수 기준으로 영역을 검사하고, 과제 이름·대상 학생 등은 건드리지 않는다.
        Problem = ValidateQuestions(out var questions)
                  ?? (Regions.Any(r => r.PageIndex >= a.Settings.PagesPerSubmission)
                      ? $"학생당 쪽수({a.Settings.PagesPerSubmission}쪽)보다 뒤쪽에 지정한 영역이 있습니다." : null)
                  ?? (questions.Any(q => q.Area?.PageIndex >= a.Settings.PagesPerSubmission)
                      ? $"학생당 쪽수({a.Settings.PagesPerSubmission}쪽)보다 뒤쪽에 자리를 정한 문항이 있습니다." : null);
        if (Problem is not null) return;
        AssignmentSettings settings;
        try
        {
            settings = new AssignmentSettings(a.Settings.PagesPerSubmission, a.Settings.FixedGrade,
                Regions.Select(r => new Region(r.Kind, r.PageIndex, r.Rect)).ToList(), questions);
        }
        catch (ArgumentException ex)
        {
            Problem = ex.Message;
            return;
        }
        var saved = a with { Settings = settings };
        try
        {
            _assignments.Update(saved);
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            Problem = $"저장하지 못했습니다: {ex.Message}";
            StorageFailed = true;
            return;
        }
        StatusMessage = $"영역 {Regions.Count}개와 문항 {questions.Count}개를 저장했습니다.";
        // 저장한 이름은 더 이상 자동으로 바꾸지 않고, 진행 중인 제목 읽기도 버린다.
        foreach (var q in Questions)
        {
            q.HasGeneratedLabel = false;
            q.ReadVersion++;
        }
        Replace(saved);
    }

    /// <summary>
    /// 저장한 과제로 목록·선택을 바꾼다. 영역·문항은 저장한 값 그대로라 다시 불러오지 않고,
    /// 다른 화면에는 바뀐 과제를 알린다. 저장하지 않은 기본 정보 입력은 남긴다.
    /// </summary>
    private void Replace(Assignment saved)
    {
        var i = Assignments.ToList().FindIndex(x => x.Id == saved.Id);
        _replacing = true;
        try
        {
            if (i >= 0) Assignments[i] = saved;
            Selected = saved;
        }
        finally
        {
            _replacing = false;
        }
    }

    /// <summary>저장한 과제 객체만 바꾸는 중(입력 칸을 다시 채우지 않는다).</summary>
    private bool _replacing;

    /// <summary>
    /// 마지막 떠나기 확인이 DB·파일 오류 때문에 머물렀다(앱을 닫을 때는 그래도 닫을지 한 번 더 묻는다).
    /// </summary>
    public bool StorageFailed { get; private set; }

    /// <summary>DB·파일 오류로 저장하지 못한 채 앱을 닫을지 묻는다.</summary>
    public bool ConfirmCloseAnyway()
        => _dialogs.Confirm("앱 닫기", "저장하지 못한 입력이 있습니다. 그래도 닫을까요?\n\n닫으면 저장하지 않은 입력은 사라집니다.");

    /// <summary>DB·파일에 쓰지 못한 오류(화면에 알리고 입력은 그대로 둔다).</summary>
    private static bool IsStorageFailure(Exception ex)
        => ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException;

    /// <summary>저장한 과제 객체로 바꾸는 중. 그 사이 잠깐 비는 선택은 다른 화면에 넘기지 않는다.</summary>
    public bool IsReplacing => _replacing;

    private string? ValidateQuestions(out List<QuestionSpec> questions)
    {
        questions = Questions.Select(q => q.ToSpec()).ToList();
        if (questions.Any(q => q.Label.Length == 0)) return "문항 이름을 입력하세요.";
        if (Questions.FirstOrDefault(q => q.TitleNeedsCheck) is QuestionItem unchecked_)
            return $"스캔에서 읽은 문항 제목 ‘{unchecked_.Label}’을(를) 확인하세요. 학생 이름 등 개인정보가 없으면 ‘확인’을 누르거나 고쳐 적으세요.";
        if (Questions.Any(q => q.IsObserved && string.IsNullOrWhiteSpace(q.Common)))
            return "누적 관찰 문항으로 이어 붙일 이름을 고르거나 적으세요(이어 붙이지 않으려면 체크를 끄세요).";
        if (questions.Select(q => q.Label).Distinct(StringComparer.Ordinal).Count() != questions.Count) return "같은 이름의 문항이 있습니다.";
        return null;
    }

    /// <summary>‘영역 · 문항’에서 저장하지 않은 변경을 버리고 저장한 값으로 되돌린다.</summary>
    public void DiscardRegionEdits()
    {
        if (Selected is not Assignment a) return;
        Regions.Clear();
        foreach (var r in a.Settings.Regions) Regions.Add(new RegionItem(r.Kind, r.PageIndex, r.Rect));
        LoadQuestions(a.Settings);
        Problem = null;
    }

    /// <summary>
    /// ‘영역 · 문항’에서 저장하지 않은 변경이 있으면 저장·버리기·머물기를 묻는다. 떠나도 되면 true.
    /// 저장하지 못하면 알리고 머문다(학생 연결·OCR은 저장한 설정을 쓰므로 그대로 넘어가지 않는다).
    /// </summary>
    public bool ConfirmLeaveRegions()
    {
        StorageFailed = false;
        if (!HasUnsavedRegions) return true;
        switch (_dialogs.AskSaveDraft("영역 · 문항 저장", "4단계 ‘영역 · 문항’에서 저장하지 않은 변경이 있습니다.\n\n"
                                                       + "예: 저장하고 넘어갑니다.\n아니요: 변경을 버리고 저장한 영역·문항으로 되돌립니다.\n취소: 이 화면에 머뭅니다."))
        {
            case DraftChoice.Save:
                SaveRegions();
                if (Problem is null) return true;
                _dialogs.Notify("영역 · 문항 저장", $"저장하지 못했습니다: {Problem}\n\n4단계에서 고친 뒤 다시 저장하세요.");
                return false;
            case DraftChoice.Discard:
                DiscardRegionEdits();
                return true;
            default:
                return false;
        }
    }

    /// <summary>저장한 과제와 기본 정보·대상 학급·대상 학생이 다르다(새 과제는 이름을 적었으면 저장 전으로 본다).</summary>
    public bool HasUnsavedBasics()
    {
        if (Selected is not Assignment a) return Name.Trim().Length > 0;
        var classes = Classes.Where(c => c.Selected).Select(c => c.Label).ToHashSet(StringComparer.Ordinal);
        var targets = Targets.Where(t => t.Included).Select(t => t.Entry.StudentId).ToHashSet();
        return Name.Trim() != a.Name || DateOnly.FromDateTime(AssignedOn) != a.AssignedOn
               || PagesPerSubmission != a.Settings.PagesPerSubmission || FixedGrade != a.Settings.FixedGrade
               || !classes.SetEquals(a.ClassLabels) || !targets.SetEquals(_assignments.Targets(a.Id));
    }

    /// <summary>
    /// ‘과제 만들기’에서 저장하지 않은 입력이 있으면 저장·버리기·머물기를 묻는다. 떠나도 되면 true.
    /// 새 과제에서 ‘아니요’는 저장하지 않고 넘어가되 입력은 남긴다.
    /// </summary>
    public bool ConfirmLeaveBasics()
    {
        StorageFailed = false;
        bool unsaved;
        try
        {
            unsaved = HasUnsavedBasics();
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            // 저장 여부를 확인할 수 없으면 입력을 지키려고 머문다.
            StorageFailed = true;
            _dialogs.Notify("과제 저장", $"저장한 과제를 읽지 못해 저장하지 않은 입력이 있는지 확인하지 못했습니다: {ex.Message}\n\n입력은 그대로 두었습니다.");
            return false;
        }
        if (!unsaved) return true;
        var isNew = Selected is null;
        var message = isNew
            ? "2단계에서 만든 새 과제를 아직 저장하지 않았습니다.\n\n예: 저장하고 넘어갑니다.\n아니요: 저장하지 않고 넘어갑니다(입력한 내용은 2단계에 남습니다).\n취소: 이 화면에 머뭅니다."
            : "2단계 ‘과제 만들기’에서 저장하지 않은 변경이 있습니다.\n\n예: 저장하고 넘어갑니다.\n아니요: 변경을 버리고 저장한 과제로 되돌립니다.\n취소: 이 화면에 머뭅니다.";
        switch (_dialogs.AskSaveDraft("과제 저장", message))
        {
            case DraftChoice.Save:
                Save();
                if (Problem is null) return true;
                _dialogs.Notify("과제 저장", $"저장하지 못했습니다: {Problem}\n\n2단계에서 고친 뒤 ‘과제 저장’을 누르세요.");
                return false;
            case DraftChoice.Discard:
                if (Selected is Assignment a)
                {
                    // 선택한 과제는 저장한 값 그대로다. 대상 학생·명단만 먼저 읽고, 읽은 뒤에는 DB를 다시 읽지 않고 입력 칸을 되돌린다.
                    // 읽지 못하면 선택·입력을 그대로 두고 머문다.
                    HashSet<Guid> included;
                    IReadOnlyList<RosterEntry> roster;
                    try
                    {
                        included = _assignments.Targets(a.Id).ToHashSet();
                        roster = _roster.Load(a.Term);
                    }
                    catch (Exception ex) when (IsStorageFailure(ex))
                    {
                        StorageFailed = true;
                        _dialogs.Notify("과제 저장", $"저장한 과제를 읽지 못해 되돌리지 못했습니다: {ex.Message}\n\n입력은 그대로 두었습니다.");
                        return false;
                    }
                    RestoreBasics(a, included, roster);
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>저장하지 않은 기본 정보·영역·문항을 모두 처리한다(과제를 바꾸거나 앱을 닫기 전). 떠나도 되면 true.</summary>
    public bool ConfirmLeaveDrafts() => ConfirmLeaveRegions() && ConfirmLeaveBasics();

    /// <summary>
    /// 화면에서 고르는 과제(목록·머리 줄 ‘과제’ 칸). 다른 과제로 바꾸기 전에 저장하지 않은 입력을 묻고,
    /// 머물면 고른 과제를 그대로 둔다. 목록을 다시 채우는 동안의 빈 선택은 그대로 넘긴다.
    /// </summary>
    public Assignment? PickedAssignment
    {
        get => Selected;
        set
        {
            if (value?.Id == Selected?.Id && value is not null) return;
            if (value is null || _loading || _replacing)
            {
                Selected = value;
                return;
            }
            var destination = value.Id;
            if (!ConfirmLeaveDrafts())
            {
                StayOnPick();
                return;
            }
            // 저장·버리기가 목록을 새로 채웠을 수 있으므로 고른 과제를 새 목록에서 다시 찾는다.
            Selected = Assignments.FirstOrDefault(x => x.Id == destination) ?? value;
            SynchronizationContext.Current?.Post(_ => OnPropertyChanged(nameof(PickedAssignment)), null);
        }
    }

    /// <summary>바꾸려던 선택을 되돌린다(바인딩이 값을 넘기는 중이므로 지금과 잠시 뒤에 한 번 더 알린다).</summary>
    private void StayOnPick()
    {
        OnPropertyChanged(nameof(PickedAssignment));
        SynchronizationContext.Current?.Post(_ => OnPropertyChanged(nameof(PickedAssignment)), null);
    }

    [RelayCommand]
    private void Save()
    {
        AssignmentSettings? settings;
        try
        {
            Problem = Validate(out settings);
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            Problem = $"저장하지 못했습니다: {ex.Message}";
            StorageFailed = true;
            return;
        }
        if (Problem is not null || Term is null || settings is null) return;

        var classes = Classes.Where(c => c.Selected).Select(c => c.Label).ToList();
        var day = DateOnly.FromDateTime(AssignedOn);
        var saved = Selected is null
            ? new Assignment(Guid.NewGuid(), Term, Name.Trim(), day, classes, settings, AssignmentFolders.SafeName(Name.Trim()))
            : Selected with { Name = Name.Trim(), AssignedOn = day, ClassLabels = classes, Settings = settings };

        // 작업 폴더를 먼저 준비한다. 실패하면 아무것도 저장하지 않는다.
        try
        {
            var paths = AssignmentFolders.For(_workRoot, saved);
            Directory.CreateDirectory(paths.Pending);
            Directory.CreateDirectory(paths.Done);
            Directory.CreateDirectory(paths.Unsorted);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Problem = $"과제 폴더를 만들 수 없습니다: {ex.Message}";
            return;
        }

        var targets = Targets.Where(t => t.Included).Select(t => t.Entry.StudentId).ToList();
        try
        {
            if (Selected is null)
            {
                _assignments.Create(saved, targets);
                StatusMessage = $"과제를 만들었습니다. 대상 학생 {targets.Count}명.";
            }
            else
            {
                _assignments.Update(saved, targets);
                StatusMessage = $"과제 설정과 대상 학생 {targets.Count}명을 저장했습니다. 작업 폴더는 그대로입니다.";
            }
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            Problem = $"저장하지 못했습니다: {ex.Message}";
            StorageFailed = true;
            return;
        }
        ReloadList(saved.Id);
    }

    private string? Validate(out AssignmentSettings? settings)
    {
        settings = null;
        if (Term is null) return "학기를 먼저 고르세요.";
        var name = Name.Trim();
        if (name.Length == 0) return "과제 이름을 입력하세요.";
        if (!Classes.Any(c => c.Selected)) return "대상 학급을 하나 이상 고르세요.";
        if (!Targets.Any(t => t.Included)) return "대상 학생을 한 명 이상 체크하세요.";
        var others = _assignments.List(Term).Where(a => a.Id != Selected?.Id).ToList();
        if (others.Any(a => string.Equals(a.Name.Trim(), name, StringComparison.Ordinal)))
            return "같은 학기에 같은 이름의 과제가 있습니다.";
        if (Selected is null)
        {
            var folder = AssignmentFolders.SafeName(name);
            if (others.Any(a => string.Equals(a.FolderName ?? AssignmentFolders.SafeName(a.Name), folder, StringComparison.OrdinalIgnoreCase)))
                return $"다른 과제와 작업 폴더 이름({folder})이 겹칩니다. 이름을 바꾸세요.";
        }
        // 저장한 과제의 영역·문항은 4단계 ‘영역 · 문항’에서만 바꾼다(여기서는 저장한 값을 그대로 둔다).
        // 새 과제(설정 복사 포함)는 지금 가진 영역·문항으로 만든다.
        IReadOnlyList<Region> regions;
        IReadOnlyList<QuestionSpec> questions;
        if (Selected is Assignment stored)
        {
            regions = stored.Settings.Regions;
            questions = stored.Settings.Questions;
        }
        else
        {
            if (ValidateQuestions(out var drafted) is string problem) return problem;
            regions = Regions.Select(r => new Region(r.Kind, r.PageIndex, r.Rect)).ToList();
            questions = drafted;
        }
        if (regions.Any(r => r.PageIndex >= PagesPerSubmission))
            return "학생당 쪽수보다 뒤쪽에 지정한 영역이 있습니다. 4단계 ‘영역 · 문항’에서 지우거나 쪽수를 늘리세요.";
        if (questions.Any(q => q.Area?.PageIndex >= PagesPerSubmission))
            return "학생당 쪽수보다 뒤쪽에 자리를 정한 문항이 있습니다. 4단계 ‘영역 · 문항’에서 자리를 지우거나 쪽수를 늘리세요.";
        try
        {
            settings = new AssignmentSettings(PagesPerSubmission, FixedGrade, regions.ToList(), questions.ToList());
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
        return null;
    }

    private void ReloadList(Guid? select)
    {
        Assignments.Clear();
        if (Term is null) return;
        foreach (var a in _assignments.List(Term)) Assignments.Add(a);
        if (select is Guid id) Selected = Assignments.FirstOrDefault(a => a.Id == id);
    }

    /// <summary>기본 정보·대상 학급·대상 학생 입력 칸을 저장한 과제 값으로 되돌린다(DB를 읽지 않는다).</summary>
    private void RestoreBasics(Assignment a, HashSet<Guid> included, IReadOnlyList<RosterEntry> roster)
    {
        _loading = true;
        try
        {
            Name = a.Name;
            AssignedOn = a.AssignedOn.ToDateTime(TimeOnly.MinValue);
            PagesPerSubmission = a.Settings.PagesPerSubmission;
            FixedGrade = a.Settings.FixedGrade;
            foreach (var c in Classes) c.Selected = a.ClassLabels.Contains(c.Label);
            FillTargets(a, included, roster);
        }
        finally
        {
            _loading = false;
        }
        Problem = null;
    }

    private void LoadTargets(Assignment a) => FillTargets(a, _assignments.Targets(a.Id).ToHashSet(), _roster.Load(a.Term));

    private void FillTargets(Assignment a, HashSet<Guid> included, IReadOnlyList<RosterEntry> roster)
    {
        Targets.Clear();
        foreach (var e in roster.Where(e => a.ClassLabels.Contains(e.ClassLabel) || included.Contains(e.StudentId))
                     .OrderBy(e => e.ClassLabel, StringComparer.Ordinal).ThenBy(e => e.Number).ThenBy(e => e.StudentNumber, StringComparer.Ordinal))
            AddTarget(e, included.Contains(e.StudentId));
    }
}
