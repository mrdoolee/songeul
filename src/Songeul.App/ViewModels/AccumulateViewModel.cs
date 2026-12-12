using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Songeul.App.Services;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Export;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Xlsx;

namespace Songeul.App.ViewModels;

public sealed record AccumulateEntryView(CumulativeEntry Entry)
{
    public string Date => Entry.Assignment.AssignedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public string AssignmentName => Entry.Assignment.Name;
    public string Common => Entry.Common;
    public string Label => Entry.Label;
    public string Answer => Entry.Answer;
}

/// <summary>학생별 누적 조회(날짜순)와 과제별·누적 XLSX·HWPX 내보내기.</summary>
public sealed partial class AccumulateViewModel : ObservableObject
{
    private const string XlsxFilter = "Excel 통합 문서 (*.xlsx)|*.xlsx";
    private const string HwpxFilter = "한/글 문서 (*.hwpx)|*.hwpx";

    private readonly AssignmentRepository _assignments;
    private readonly RosterRepository _roster;
    private readonly SubmissionOverview _overview;
    private readonly HwpxExporter _hwpx;
    private readonly IFileDialogService _dialogs;
    private IReadOnlyList<CumulativeEntry> _entries = [];

    public ObservableCollection<RosterEntry> Students { get; } = [];
    public ObservableCollection<AccumulateEntryView> Entries { get; } = [];

    [ObservableProperty] private Term? _term;
    [ObservableProperty] private Assignment? _assignment;
    [ObservableProperty] private RosterEntry? _selectedStudent;
    [ObservableProperty] private AccumulateEntryView? _selectedEntry;
    [ObservableProperty] private bool _onePerStudent;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private string _summary = "";

    public AccumulateViewModel(AssignmentRepository assignments, RosterRepository roster, SubmissionOverview overview, HwpxExporter hwpx, IFileDialogService dialogs)
    {
        _assignments = assignments;
        _roster = roster;
        _overview = overview;
        _hwpx = hwpx;
        _dialogs = dialogs;
    }

    public bool HwpxAvailable => _hwpx.Available;

    partial void OnTermChanged(Term? value) => Refresh();

    partial void OnSelectedStudentChanged(RosterEntry? value) => ShowStudent();


    public void Refresh()
    {
        var keep = SelectedStudent?.StudentId;
        Students.Clear();
        _entries = [];
        if (Term is Term t)
        {
            var assignments = _assignments.List(t).Select(a => (a, _overview.Load(a))).ToList();
            _entries = ResultExport.Cumulative(assignments.Select(x => (x.a, (IReadOnlyList<SubmissionInfo>)x.Item2)).ToList());
            foreach (var s in ResultExport.Ordered(_roster.Load(t))) Students.Add(s);
            Summary = $"과제 {assignments.Count} · 누적 관찰 문항에 이어 붙인 답 {_entries.Count}개";
        }
        else Summary = "";
        SelectedStudent = Students.FirstOrDefault(s => s.StudentId == keep) ?? Students.FirstOrDefault();
        ShowStudent();
    }

    private void ShowStudent()
    {
        Entries.Clear();
        if (SelectedStudent is not RosterEntry s) return;
        foreach (var e in _entries.Where(e => e.Student.StudentId == s.StudentId).OrderBy(e => e.Assignment.AssignedOn).ThenBy(e => e.Common, StringComparer.Ordinal))
            Entries.Add(new AccumulateEntryView(e));
        SelectedEntry = Entries.FirstOrDefault();
    }

    [RelayCommand]
    private void OpenOriginal(AccumulateEntryView? entry)
    {
        entry ??= SelectedEntry;
        var page = entry?.Entry.Submission.Group.Pages.FirstOrDefault(p => p.Id == entry.Entry.PageId);
        if (page?.WorkingPath is string path && File.Exists(path)) _dialogs.OpenFile(path);
        else StatusMessage = "원본 사본을 찾을 수 없습니다.";
    }

    private (IReadOnlyList<RosterEntry> Targets, IReadOnlyList<SubmissionInfo> Infos)? AssignmentData()
    {
        if (Assignment is not Assignment a) return null;
        var ids = _assignments.Targets(a.Id).ToHashSet();
        return (_roster.Load(a.Term).Where(s => ids.Contains(s.StudentId)).ToList(), _overview.Load(a));
    }

    [RelayCommand]
    private void ExportAssignmentXlsx()
    {
        if (Assignment is not Assignment a || AssignmentData() is not var (targets, infos)) { Problem = "2단계에서 과제를 고르세요."; return; }
        var path = _dialogs.PickSavePath($"{AssignmentFolders.SafeName(a.Name)}_결과.xlsx", XlsxFilter);
        if (path is null) return;
        Run(() => TableXlsxWriter.Write(path, [ResultExport.AssignmentTable(a, targets, infos), ResultExport.UnsortedTable(infos)]), $"과제 결과를 저장했습니다: {Path.GetFileName(path)}");
    }

    [RelayCommand]
    private void ExportCumulativeXlsx()
    {
        if (Term is not Term t) return;
        Refresh();
        var path = _dialogs.PickSavePath($"{t.SchoolYear}-{t.Semester}_누적.xlsx", XlsxFilter);
        if (path is null) return;
        Run(() => TableXlsxWriter.Write(path, [ResultExport.CumulativeTable(_entries, _roster.Load(t))]), $"누적 결과를 저장했습니다: {Path.GetFileName(path)}");
    }

    [RelayCommand]
    private async Task ExportAssignmentHwpx()
    {
        if (Assignment is not Assignment a || AssignmentData() is not var (targets, infos)) { Problem = "2단계에서 과제를 고르세요."; return; }
        await ExportHwpx(a.Name, ResultExport.AssignmentSections(a, targets, infos), $"{AssignmentFolders.SafeName(a.Name)}_결과.hwpx");
    }

    [RelayCommand]
    private async Task ExportCumulativeHwpx()
    {
        if (Term is not Term t) return;
        Refresh();
        await ExportHwpx($"{t} 누적", ResultExport.CumulativeSections(_entries, _roster.Load(t)), $"{t.SchoolYear}-{t.Semester}_누적.hwpx");
    }

    private async Task ExportHwpx(string title, IReadOnlyList<StudentSection> sections, string defaultName)
    {
        Problem = null;
        if (sections.Count == 0) { Problem = "내보낼 학생이 없습니다."; return; }
        string? target = OnePerStudent ? _dialogs.PickFolder() : _dialogs.PickSavePath(defaultName, HwpxFilter);
        if (target is null) return;
        IsBusy = true;
        try
        {
            if (OnePerStudent)
            {
                var problems = await _hwpx.WritePerStudentAsync(target, title, sections, CancellationToken.None);
                Problem = problems.Count == 0 ? null : string.Join("\n", problems);
                StatusMessage = $"학생별 HWPX {sections.Count - problems.Count}개를 만들었습니다.";
            }
            else
            {
                Problem = await _hwpx.WriteOneAsync(target, title, sections, CancellationToken.None);
                if (Problem is null) StatusMessage = $"HWPX를 저장했습니다: {Path.GetFileName(target)}";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Run(Action work, string done)
    {
        Problem = null;
        try
        {
            work();
            StatusMessage = done;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem = "저장하지 못했습니다: " + ex.Message;
        }
    }
}
