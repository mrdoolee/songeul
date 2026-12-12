using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows.Media.Imaging;
using Songeul.App.Services;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Matching;
using Songeul.Core.Scans;
using Songeul.Core.Submissions;
using Songeul.Infrastructure.Recognition;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.ViewModels;

/// <summary>화면에 보일 식별 칸 하나: 원본 쪽에서 자를 위치와 인식 문자열. 칸 그림은 백그라운드에서 채운다.</summary>
public sealed partial class FieldView(string label, string imagePath, NormalizedRect rect, string rawText) : ObservableObject
{
    public string Label { get; } = label;
    public string ImagePath { get; } = imagePath;
    public NormalizedRect Rect { get; } = rect;
    public string RawText { get; } = rawText;
    [ObservableProperty] private BitmapSource? _image;
}

/// <summary>제출 건 한 줄.</summary>
public sealed partial class LinkRow : ObservableObject
{
    public required int Index { get; init; }
    public required IReadOnlyList<ScanPage> Pages { get; init; }
    /// <summary>제출 건 열쇠(연결이 저장되는 id). 미리보기는 실제 첫 쪽(FirstPage)을 쓴다.</summary>
    public required Guid Key { get; init; }
    public ScanPage FirstPage => Pages[0];
    public required string? GroupWarning { get; init; }
    public required LinkStatus? Status { get; init; }
    public required RosterEntry? Linked { get; init; }
    public required IReadOnlyList<MatchCandidate> Candidates { get; init; }
    public required IReadOnlyList<FieldView> Fields { get; init; }
    public required string? Note { get; init; }

    /// <summary>후보를 먼저, 그다음 나머지 대상 학생.</summary>
    public required IReadOnlyList<RosterEntry> ChoiceOptions { get; init; }

    [ObservableProperty] private RosterEntry? _choice;
    [ObservableProperty] private BitmapSource? _preview;

    public bool HasCandidates => Candidates.Count > 0;

    public string StatusLabel => Status switch
    {
        LinkStatus.Auto => "자동 연결",
        LinkStatus.NeedsReview => "확인 필요",
        LinkStatus.Confirmed => "확정",
        LinkStatus.Unresolved => "분류안됨",
        _ => "인식 전",
    };
}

/// <summary>정정 목록의 한 줄. 학생을 고르거나 분류안됨으로 두고, 한 학생에게 둘 이상이면 현재 제출본을 고른다.</summary>
public sealed partial class CorrectionRow : ObservableObject
{
    public required Guid FirstPageId { get; init; }
    public required int Index { get; init; }
    public required string CurrentLabel { get; init; }
    public required bool PulledIn { get; init; }
    public required IReadOnlyList<RosterEntry> Options { get; init; }
    internal Action<CorrectionRow>? Changed { get; set; }

    [ObservableProperty] private RosterEntry? _decision;
    [ObservableProperty] private bool _unresolved;
    [ObservableProperty] private bool _isCurrent;
    [ObservableProperty] private bool _needsCurrentChoice;

    public string Origin => PulledIn ? "같은 학생이라 함께 확인" : "교사가 바꿈";

    partial void OnDecisionChanged(RosterEntry? value)
    {
        if (value is not null) Unresolved = false;
        Changed?.Invoke(this);
    }

    partial void OnUnresolvedChanged(bool value)
    {
        if (value) Decision = null;
        Changed?.Invoke(this);
    }

    partial void OnIsCurrentChanged(bool value) => Changed?.Invoke(this);
}

/// <summary>식별 칸 인식(PC 안), 학생 대조, 교사 확정 화면.</summary>
public sealed partial class LinkingViewModel : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly AssignmentRepository _assignments;
    private readonly RosterRepository _roster;
    private readonly LinkRepository _links;
    private readonly Func<ISubmissionReader> _readerFactory;
    private ISubmissionReader? _reader;
    private List<LinkRow> _allRows = [];
    private TimeSpan? _lastElapsed;

    public ObservableCollection<LinkRow> Rows { get; } = [];
    public ObservableCollection<CorrectionRow> Corrections { get; } = [];
    private CorrectionBatch? _batch;
    private Dictionary<Guid, Guid?>? _batchSnapshot;
    private bool _syncing;

    [ObservableProperty] private string? _correctionProblem;

    [ObservableProperty] private Assignment? _assignment;
    [ObservableProperty] private bool _showOnlyNeedsReview;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private int _progress;
    [ObservableProperty] private int _progressTotal;
    [ObservableProperty] private LinkStats _stats = new(0, 0, 0, 0, 0, 0, 0);
    [ObservableProperty] private string _statsText = "";
    [ObservableProperty] private LinkRow? _selectedRow;
    [ObservableProperty] private string _searchText = "";

    /// <summary>학번·이름 검색 결과(대상 학생 중).</summary>
    public ObservableCollection<RosterEntry> SearchResults { get; } = [];

    private readonly ScanImageCache _images;
    private CancellationTokenSource? _prefetch;
    private IReadOnlyList<RosterEntry> _targets = [];

    public LinkingViewModel(AssignmentRepository assignments, RosterRepository roster, LinkRepository links, Func<ISubmissionReader> readerFactory,
        ScanImageCache? images = null)
    {
        _assignments = assignments;
        _roster = roster;
        _links = links;
        _readerFactory = readerFactory;
        _images = images ?? new ScanImageCache();
    }

    public ScanImageCache Images => _images;

    partial void OnSelectedRowChanged(LinkRow? value)
    {
        SearchText = "";
        if (value is null) return;
        _ = ShowImagesAsync(value);
        // 다음 몇 건의 쪽 그림을 미리 읽어 넘길 때 바로 보이게 한다.
        var at = Rows.IndexOf(value);
        foreach (var next in Rows.Skip(at + 1).Take(3))
            _ = _images.PreviewAsync(next.FirstPage.WorkingPath);
    }

    /// <summary>고른 제출 건의 칸 그림과 첫 쪽 미리보기를 채운다. 이미 잘라 둔 칸은 바로 보인다.</summary>
    public async Task ShowImagesAsync(LinkRow row)
    {
        foreach (var f in row.Fields)
            if (f.Image is null && _images.TryGetCrop(f.ImagePath, f.Rect, out var ready)) f.Image = ready;
        var preview = _images.PreviewAsync(row.FirstPage.WorkingPath);
        foreach (var f in row.Fields.Where(f => f.Image is null))
            f.Image = await _images.CropAsync(f.ImagePath, f.Rect);
        row.Preview = await preview;
    }

    /// <summary>
    /// 목록을 다시 만든 뒤 확인할 건부터 칸 그림을 백그라운드에서 미리 잘라 둔다.
    /// </summary>
    private void StartPrefetch()
    {
        _prefetch?.Cancel();
        var cts = _prefetch = new CancellationTokenSource();
        var order = _allRows.Where(r => r.Status is LinkStatus.NeedsReview or null).Concat(_allRows.Where(r => r.Status is not (LinkStatus.NeedsReview or null)))
            .SelectMany(r => r.Fields.Select(f => (f.ImagePath, f.Rect))).ToList();
        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            foreach (var (path, rect) in order)
            {
                if (token.IsCancellationRequested) return;
                await _images.CropAsync(path, rect).ConfigureAwait(false);
            }
        }, token);
    }

    partial void OnSearchTextChanged(string value)
    {
        SearchResults.Clear();
        var q = value.Trim();
        if (q.Length == 0) return;
        foreach (var e in Search(_targets, q).Take(8)) SearchResults.Add(e);
    }

    /// <summary>학번 앞부분·포함, 이름 포함으로 찾는다. 학번이 정확히 같으면 맨 앞.</summary>
    public static IEnumerable<RosterEntry> Search(IEnumerable<RosterEntry> targets, string query)
    {
        var q = query.Replace(" ", "", StringComparison.Ordinal);
        return targets
            .Select(e => (e, rank: e.StudentNumber == q ? 0
                : e.StudentNumber.StartsWith(q, StringComparison.Ordinal) ? 1
                : e.Name == q ? 2
                : e.Name.StartsWith(q, StringComparison.Ordinal) ? 3
                : e.Name.Contains(q, StringComparison.Ordinal) ? 4
                : e.StudentNumber.Contains(q, StringComparison.Ordinal) ? 5 : -1))
            .Where(x => x.rank >= 0)
            .OrderBy(x => x.rank).ThenBy(x => x.e.StudentNumber, StringComparer.Ordinal)
            .Select(x => x.e);
    }

    /// <summary>검색 결과·후보에서 학생을 고른다(아직 확정하지 않음).</summary>
    [RelayCommand]
    private void Choose(RosterEntry? entry)
    {
        if (entry is null || SelectedRow is null) return;
        SelectedRow.Choice = SelectedRow.ChoiceOptions.FirstOrDefault(o => o.StudentId == entry.StudentId) ?? entry;
    }

    /// <summary>검색창에서 Enter: 맨 위 검색 결과로 고르고 바로 확정한다.</summary>
    [RelayCommand]
    private void ConfirmTopSearch()
    {
        if (SelectedRow is not LinkRow row || SearchResults.Count == 0) return;
        Choose(SearchResults[0]);
        Confirm(row);
    }

    partial void OnAssignmentChanged(Assignment? value)
    {
        _prefetch?.Cancel();
        _images.Clear();
        _batch = null;
        Corrections.Clear();
        CorrectionProblem = null;
        Problem = null;
        _lastElapsed = null;
        Reload();
    }

    partial void OnShowOnlyNeedsReviewChanged(bool value) => ApplyFilter();

    /// <summary>스캔을 새로 가져오거나 묶음을 바꾼 뒤 목록을 다시 만든다.</summary>
    public void Refresh() => Reload();

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task RecognizeAll(CancellationToken cancellation)
    {
        if (Assignment is not Assignment a) return;
        Problem = null;
        try
        {
            _reader ??= _readerFactory();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or IOException
                                       or Microsoft.ML.OnnxRuntime.OnnxRuntimeException or InvalidOperationException)
        {
            Problem = $"PC 안 인식 모델을 불러오지 못했습니다: {ex.Message}";
            return;
        }

        var reader = _reader;
        var targets = Targets(a);
        var existing = _links.List(a.Id).ToDictionary(l => l.FirstPageId);
        var groups = PageGrouper.Group(_assignments.Pages(a.Id), a.Settings.PagesPerSubmission);
        var todo = groups.Where(g => !(existing.TryGetValue(g.Key, out var l) && l.Status is LinkStatus.Confirmed or LinkStatus.Unresolved)).ToList();
        ProgressTotal = todo.Count;
        Progress = 0;
        StatusMessage = $"식별 칸을 읽는 중입니다… (0/{todo.Count})";
        var watch = Stopwatch.StartNew();

        var results = new List<(Guid FirstPageId, MatchResult Match, SubmissionReading? Reading)>();
        var stopped = false;
        try
        {
            await Task.Run(() =>
            {
                foreach (var g in todo)
                {
                    cancellation.ThrowIfCancellationRequested();
                    results.Add(ReadOne(reader, a, g, targets));
                    Progress = results.Count;
                }
            }, cancellation);
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }

        watch.Stop();
        _lastElapsed = watch.Elapsed;
        var current = groups.Select(g => g.Key).ToList();
        var plan = LinkPlanner.Plan(results.Select(r => (r.FirstPageId, r.Match)).ToList(), existing.Values.ToList(), current);
        var readings = results.ToDictionary(r => r.FirstPageId, r => r.Reading);
        foreach (var p in plan)
        {
            // 이번에 읽지 않은 건(충돌로 내려간 기존 자동 연결)은 저장된 인식값을 그대로 둔다.
            var json = readings.TryGetValue(p.FirstPageId, out var reading)
                ? JsonSerializer.Serialize(reading, Json)
                : existing.TryGetValue(p.FirstPageId, out var old) ? old.ReadingJson : "null";
            _links.UpsertRecognition(new SubmissionLink(a.Id, p.FirstPageId, p.StudentId, p.AutoStudentId, p.Status, json, p.Note, p.AutoApplied));
        }
        StatusMessage = stopped
            ? $"인식을 멈췄습니다. 읽은 {results.Count}건은 저장했습니다."
            : $"식별 칸 {results.Count}건을 읽었습니다 ({_lastElapsed.Value.TotalSeconds:0.0}초).";
        Reload();
        LinksChanged?.Invoke();
    }

    /// <summary>
    /// 제출 건 하나를 읽고 대조한다. 이미지 오류는 이 건만 확인 필요로 남긴다.
    /// 같은 종류 칸 충돌과 쪽이 모자란 여러 쪽 제출 건은 자동 연결하지 않는다.
    /// </summary>
    private static (Guid FirstPageId, MatchResult Match, SubmissionReading? Reading) ReadOne(
        ISubmissionReader reader, Assignment a, SubmissionGroup g, IReadOnlyList<RosterEntry> targets)
    {
        SubmissionReading reading;
        try
        {
            reading = reader.Read(a, g.Pages);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                       or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            return (g.Key, new MatchResult(MatchOutcome.NeedsReview, null, [], [$"스캔 이미지를 읽지 못했습니다: {ex.Message}"]), null);
        }

        var match = StudentMatcher.Match(reading.Reading, targets);
        var blockers = (reading.Conflicts ?? []).ToList();
        if (g.Warning is not null) blockers.Add(g.Warning);
        if (blockers.Count > 0)
            match = match with
            {
                Outcome = MatchOutcome.NeedsReview,
                Linked = null,
                Candidates = match.Linked is not null && match.Candidates.Count == 0
                    ? [new MatchCandidate(match.Linked, 100, ["읽은 값 일치"])]
                    : match.Candidates,
                Conflicts = [.. blockers, .. match.Conflicts],
            };
        return (g.Key, match, reading);
    }

    [RelayCommand]
    private void Confirm(LinkRow? row)
    {
        if (row?.Choice is null || Assignment is null) return;
        var student = row.Choice.StudentId;
        var elsewhere = _links.List(Assignment.Id).Any(l => l.FirstPageId != row.Key && l.StudentId == student
                                                            && l.Status is LinkStatus.Confirmed or LinkStatus.Auto && Rows.Concat(_allRows).Any(r => r.Key == l.FirstPageId));
        // 교사가 이미 정한 연결을 바꾸거나, 고른 학생에게 다른 제출 건이 있으면 정정 목록에 모아 함께 확인한다.
        if (_batch is not null || elsewhere || row.Status == LinkStatus.Confirmed && row.Linked?.StudentId != student)
        {
            AddCorrection(row.Key, student);
            StatusMessage = "정정 목록에 넣었습니다. 함께 확인할 제출 건까지 정한 뒤 ‘정정 적용’을 누르세요.";
            return;
        }
        if (!TryWrite(() => _links.Confirm(Assignment.Id, row.Key, student))) return;
        Reload(row.Index);
        LinksChanged?.Invoke();
    }

    /// <summary>연결을 쓴다. 그사이 명단에서 지운 학생이면 쓰지 않고 알린 뒤 목록을 다시 읽는다.</summary>
    private bool TryWrite(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (StudentNotOnRosterException ex)
        {
            Problem = ex.Message;
            Reload();
            return false;
        }
    }

    /// <summary>
    /// 재스캔·교체본으로 연결한다: 기존 제출본은 그대로 두고, 이 건이 연결과 모든 쪽 OCR을 마치면 자동으로 현재 제출본이 된다.
    /// </summary>
    [RelayCommand]
    private void ConfirmAsReplacement(LinkRow? row)
    {
        if (row?.Choice is null || Assignment is null) return;
        if (row.Status is LinkStatus.Confirmed or LinkStatus.Unresolved || _batch is not null)
        {
            StatusMessage = "이미 교사가 정한 제출 건은 정정 목록으로 바꾸세요. 교체본 연결은 아직 정하지 않은 재스캔에만 씁니다.";
            return;
        }
        var choice = row.Choice.StudentId;
        if (!TryWrite(() => _links.Confirm(Assignment.Id, row.Key, choice))) return;
        StatusMessage = "교체본으로 연결했습니다. 모든 쪽 OCR이 끝나면 현재 제출본이 되고 이전 제출본은 이력으로 남습니다.";
        Reload(row.Index);
        LinksChanged?.Invoke();
    }

    [RelayCommand]
    private void MarkUnresolved(LinkRow? row)
    {
        if (row is null || Assignment is null) return;
        if (_batch is not null)
        {
            _batch.MarkUnresolved(row.Key);
            SyncCorrections();
            return;
        }
        _links.Confirm(Assignment.Id, row.Key, null);
        Reload(row.Index);
        LinksChanged?.Invoke();
    }

    // ---- 정정 목록 ----

    private void AddCorrection(Guid firstPage, Guid? student)
    {
        if (Assignment is not Assignment a) return;
        if (_batch is null)
        {
            _batchSnapshot = CurrentLinked(a);
            _batch = new CorrectionBatch(_batchSnapshot);
        }
        _batch.Set(firstPage, student);
        SyncCorrections();
    }

    [RelayCommand]
    private void AddToCorrections(LinkRow? row)
    {
        if (row is null) return;
        AddCorrection(row.Key, null);
    }

    /// <summary>지금 연결 상태(확정·자동 연결, 현재 묶음의 첫 쪽만).</summary>
    private Dictionary<Guid, Guid?> CurrentLinked(Assignment a)
        => _links.List(a.Id)
            .Where(l => l.Status is LinkStatus.Confirmed or LinkStatus.Auto && _allRows.Any(r => r.Key == l.FirstPageId))
            .ToDictionary(l => l.FirstPageId, l => l.StudentId);

    private void SyncCorrections()
    {
        if (_batch is null || Assignment is null)
        {
            Corrections.Clear();
            CorrectionProblem = null;
            return;
        }
        _syncing = true;
        var targets = Targets(Assignment);
        var byId = _roster.Load(Assignment.Term).ToDictionary(e => e.StudentId);
        var needs = _batch.StudentsNeedingDesignation().ToHashSet();
        Corrections.Clear();
        foreach (var item in _batch.Items)
        {
            var row = _allRows.FirstOrDefault(r => r.Key == item.FirstPageId);
            var current = item.CurrentStudent is Guid c && byId.TryGetValue(c, out var ce) ? $"{ce.StudentNumber} {ce.Name}" : "연결 없음";
            var correction = new CorrectionRow
            {
                FirstPageId = item.FirstPageId,
                Index = row?.Index ?? 0,
                CurrentLabel = current,
                PulledIn = item.PulledIn,
                Options = targets,
                Decision = item.Decision is Guid d ? byId.GetValueOrDefault(d) : null,
                Unresolved = item.Unresolved,
                NeedsCurrentChoice = item.Decision is Guid dd && needs.Contains(dd),
                IsCurrent = item.Decision is Guid d2 && _batch.DesignationFor(d2) == item.FirstPageId,
            };
            correction.Changed = OnCorrectionChanged;
            Corrections.Add(correction);
        }
        _syncing = false;
        var problems = _batch.Problems();
        CorrectionProblem = problems.Count == 0 ? null : string.Join(" ", problems);
        ApplyCorrectionsCommand.NotifyCanExecuteChanged();
    }

    private void OnCorrectionChanged(CorrectionRow row)
    {
        if (_syncing || _batch is null) return;
        if (row.Unresolved) _batch.MarkUnresolved(row.FirstPageId);
        else _batch.Set(row.FirstPageId, row.Decision?.StudentId);
        if (row.IsCurrent && row.Decision is RosterEntry s) _batch.Designate(s.StudentId, row.FirstPageId);
        SyncCorrections();
    }

    private bool CanApplyCorrections() => _batch is not null && _batch.Items.Count > 0 && _batch.Problems().Count == 0;

    [RelayCommand(CanExecute = nameof(CanApplyCorrections))]
    private void ApplyCorrections()
    {
        if (_batch is null || Assignment is null) return;
        // 정정 목록을 만든 뒤 묶음이 바뀌었으면 적용하지 않는다.
        Reload();
        var firstPages = _allRows.Select(r => r.Key).ToHashSet();
        var now = CurrentLinked(Assignment);
        var changed = _batchSnapshot is null || now.Count != _batchSnapshot.Count
                      || now.Any(kv => !_batchSnapshot.TryGetValue(kv.Key, out var v) || v != kv.Value);
        if (changed || _batch.Items.Any(i => !firstPages.Contains(i.FirstPageId)))
        {
            CorrectionProblem = "정정 목록을 만든 뒤 학생 연결이나 스캔 묶음이 바뀌었습니다. 정정 취소 뒤 다시 만드세요.";
            return;
        }
        var plan = _batch.Plan();
        try
        {
            _links.ApplyBatch(Assignment.Id, plan.Links, plan.Designations);
        }
        catch (StudentNotOnRosterException ex)
        {
            CorrectionProblem = ex.Message;
            return;
        }
        StatusMessage = $"정정 {plan.Links.Count}건을 한 번에 적용했습니다.";
        _batch = null;
        _batchSnapshot = null;
        SyncCorrections();
        Reload();
        LinksChanged?.Invoke();
    }

    [RelayCommand]
    private void CancelCorrections()
    {
        _batch = null;
        _batchSnapshot = null;
        SyncCorrections();
    }

    /// <summary>학생 연결이 바뀐 뒤(파일 보관 갱신 등).</summary>
    public event Action? LinksChanged;

    private IReadOnlyList<RosterEntry> Targets(Assignment a)
    {
        var ids = _assignments.Targets(a.Id).ToHashSet();
        return _roster.Load(a.Term).Where(e => ids.Contains(e.StudentId)).ToList();
    }

    private void Reload(int? selectIndex = null)
    {
        _allRows = [];
        if (Assignment is Assignment a)
        {
            var targets = Targets(a);
            _targets = targets;
            var byId = _roster.Load(a.Term).ToDictionary(e => e.StudentId);
            var links = _links.List(a.Id).ToDictionary(l => l.FirstPageId);
            var groups = PageGrouper.Group(_assignments.Pages(a.Id), a.Settings.PagesPerSubmission);
            var current = new List<SubmissionLink>();
            for (var i = 0; i < groups.Count; i++)
            {
                var g = groups[i];
                links.TryGetValue(g.Key, out var link);
                if (link is not null) current.Add(link);
                var reading = link is null ? null : Deserialize(link.ReadingJson);
                var candidates = reading is null ? [] : StudentMatcher.Match(reading.Reading, targets).Candidates;
                var linked = link?.StudentId is Guid sid ? byId.GetValueOrDefault(sid) : null;
                var suggested = link?.AutoStudentId is Guid aid ? byId.GetValueOrDefault(aid) : null;
                var first = candidates.Select(c => c.Entry).ToList();
                if (suggested is not null && !first.Contains(suggested)) first.Insert(0, suggested);
                var options = first.Concat(targets.Where(t => !first.Contains(t))).ToList();
                _allRows.Add(new LinkRow
                {
                    Index = i + 1,
                    Key = g.Key,
                    Pages = g.Pages,
                    GroupWarning = g.Warning,
                    Status = link?.Status,
                    Linked = linked,
                    Candidates = candidates,
                    Fields = reading is null ? [] : reading.Fields
                        .Select(f => FieldOf(a, g.Pages, f)).Where(f => f is not null).Select(f => f!).ToList(),
                    Note = link?.Note,
                    ChoiceOptions = options,
                    Choice = linked ?? suggested ?? options.FirstOrDefault(),
                });
            }
            Stats = LinkStats.From(current);
        }
        else
        {
            _targets = [];
            Stats = new LinkStats(0, 0, 0, 0, 0, 0, 0);
        }
        StatsText = $"제출 건 {_allRows.Count} · 자동 {Stats.Auto} · 확인 필요 {Stats.NeedsReview} · 확정 {Stats.Confirmed} · 분류안됨 {Stats.Unresolved}"
                    + $" · 교사가 바꾼 자동 연결 {Stats.AutoChangedByTeacher} · 직접 고른 건 {Stats.ManualDecisions}"
                    + (_lastElapsed is TimeSpan t ? $" · 마지막 인식 {t.TotalSeconds:0.0}초" : "");
        ApplyFilter(selectIndex);
        StartPrefetch();
    }

    private static FieldView? FieldOf(Assignment a, IReadOnlyList<ScanPage> pages, FieldRead f)
    {
        var region = a.Settings.Regions.FirstOrDefault(r => r.Kind == f.Kind && r.PageIndex == f.PageIndex);
        if (region is null || f.PageIndex >= pages.Count) return null;
        return new FieldView(RegionLabels.For(f.Kind), pages[f.PageIndex].WorkingPath, region.Rect, f.RawText);
    }

    private static SubmissionReading? Deserialize(string json)
    {
        try
        {
            var reading = JsonSerializer.Deserialize<SubmissionReading>(json, Json);
            return reading?.Reading is null ? null : reading;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void ApplyFilter(int? selectIndex = null)
    {
        Rows.Clear();
        foreach (var r in _allRows.Where(r => !ShowOnlyNeedsReview || r.Status is LinkStatus.NeedsReview or null || r.GroupWarning is not null && r.Status != LinkStatus.Confirmed))
            Rows.Add(r);
        SelectedRow = (selectIndex is int i ? Rows.FirstOrDefault(r => r.Index > i && r.Status is LinkStatus.NeedsReview or null) : null)
                      ?? Rows.FirstOrDefault();
    }
}
