using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Songeul.App.Services;
using Songeul.Core.Domain;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Xlsx;

namespace Songeul.App.ViewModels;

public sealed record PreviewRow(int SourceRow, string StudentNumber, string Name, string? ClassLabel, bool Composed, string? Problem);

public sealed partial class PrefixRow : ObservableObject
{
    [ObservableProperty] private string _prefix = "";
    [ObservableProperty] private string _classLabel = "";
}

/// <summary>명단에서 빠진 학생 한 명. 전출로 처리하거나, 새 학번 행과 같은 학생으로 이어 쓸 수 있다.</summary>
public sealed partial class MissingStudentChoice(RosterEntry entry, IReadOnlyList<IncomingRosterRow> renumberOptions) : ObservableObject
{
    public RosterEntry Entry { get; } = entry;

    /// <summary>같은 학생일 수 있는 새 행(이번 가져오기에서 추가된 행).</summary>
    public IReadOnlyList<IncomingRosterRow> RenumberOptions { get; } = renumberOptions;

    [ObservableProperty] private bool _withdraw;

    /// <summary>교사가 같은 학생으로 확인한 새 학번 행. 지정하면 전출 대신 학번 변경으로 반영한다.</summary>
    [ObservableProperty] private IncomingRosterRow? _renumberTo;
}

/// <summary>학기 선택과 명단 가져오기(미리보기·학번 조합 규칙·학급 접두사·빠진 학생 처리) 화면.</summary>
/// <summary>현재 명단에서 고치는 학생 한 명.</summary>
public sealed partial class StudentEdit(RosterEntry original) : ObservableObject
{
    public RosterEntry Original { get; } = original;
    [ObservableProperty] private string _studentNumber = original.StudentNumber;
    [ObservableProperty] private string _name = original.Name;
    // 숫자 칸은 글자로 받아 저장할 때 검사한다(잘못 적으면 이전 값이 남아 저장되지 않게).
    [ObservableProperty] private string _grade = original.Grade?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    [ObservableProperty] private string _classNo = original.ClassNo?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    [ObservableProperty] private string _number = original.Number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
    [ObservableProperty] private string _classLabel = original.ClassLabel;

    private static string Text(int? n) => n?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";

    /// <summary>처음 값과 달라졌는지(저장하지 않고 떠나면 묻는다).</summary>
    public bool IsDirty => StudentNumber != Original.StudentNumber || Name != Original.Name || ClassLabel != Original.ClassLabel
                           || Grade != Text(Original.Grade) || ClassNo != Text(Original.ClassNo) || Number != Text(Original.Number);
}

public sealed partial class RosterViewModel : ObservableObject
{
    private const string XlsxFilter = "Excel 통합 문서 (*.xlsx)|*.xlsx";

    private readonly RosterRepository _repo;
    private readonly IFileDialogService _dialogs;
    private RosterSheet? _sheet;
    private RosterDiff? _baseDiff;
    private bool _previewValid;
    private bool _termHadEntries;
    private int _validRowCount;
    private bool _canApply;

    public ObservableCollection<Term> Terms { get; } = [];
    public ObservableCollection<RosterEntry> Entries { get; } = [];
    public ObservableCollection<PreviewRow> Preview { get; } = [];
    public ObservableCollection<RosterIssue> Issues { get; } = [];
    public ObservableCollection<PrefixRow> Prefixes { get; } = [];
    public ObservableCollection<string> PrefixProblems { get; } = [];
    public ObservableCollection<MissingStudentChoice> Missing { get; } = [];

    public IReadOnlyList<int> ClassPadOptions { get; } = [0, 2];
    public IReadOnlyList<int> NumberPadOptions { get; } = [2, 3];
    public IReadOnlyList<int> SemesterOptions { get; } = [1, 2];

    [ObservableProperty] private Term? _selectedTerm;
    [ObservableProperty] private int _newTermYear = DateTime.Today.Year;
    [ObservableProperty] private int _newTermSemester = 1;
    [ObservableProperty] private int _classPad;
    [ObservableProperty] private int _numberPad = 2;
    [ObservableProperty] private string? _headerProblem;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private string? _sourceFileName;
    [ObservableProperty] private DateTime _withdrawOn = DateTime.Today;
    [ObservableProperty] private DateTime _enrollOn = DateTime.Today;
    [ObservableProperty] private bool _needsEnrollDate;
    [ObservableProperty] private string? _diffSummary;
    [ObservableProperty] private string? _pairingProblem;

    /// <summary>현재 명단에서 고치는 중인 학생(없으면 편집 칸을 숨긴다).</summary>
    [ObservableProperty] private StudentEdit? _editing;

    /// <summary>학생 수정·삭제 문제.</summary>
    [ObservableProperty] private string? _editProblem;

    public RosterViewModel(RosterRepository repo, IFileDialogService dialogs)
    {
        _repo = repo;
        _dialogs = dialogs;
        Prefixes.CollectionChanged += OnPrefixesChanged;
        ReloadTerms(null);
    }

    /// <summary>학기를 되돌리는 중(머물기를 골랐을 때).</summary>
    private bool _revertingTerm;

    partial void OnSelectedTermChanged(Term? oldValue, Term? newValue)
    {
        if (_revertingTerm) return;
        // 고치던 학생이 있으면 학기를 바꾸거나 선택을 해제(Ctrl+클릭)하기 전에 저장·버리기·머물기를 묻는다.
        if (Editing is { IsDirty: true } e && e.Original.Term != newValue && !ConfirmLeaveEdit())
        {
            _revertingTerm = true;
            SelectedTerm = oldValue;
            _revertingTerm = false;
            return;
        }
        // 다른 학기로 바꾸면 이전 학기에서 가져온 파일과 고치던 학생을 버린다(다른 학기 학생을 저장하지 않게).
        Editing = null;
        EditProblem = null;
        _sheet = null;
        ClearPreview();
        ReloadEntries();
    }

    partial void OnClassPadChanged(int value) => Recompute();
    partial void OnNumberPadChanged(int value) => Recompute();

    private void OnPrefixesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (PrefixRow row in e.OldItems ?? Array.Empty<PrefixRow>()) row.PropertyChanged -= OnPrefixEdited;
        foreach (PrefixRow row in e.NewItems ?? Array.Empty<PrefixRow>()) row.PropertyChanged += OnPrefixEdited;
        Recompute();
    }

    private void OnPrefixEdited(object? sender, PropertyChangedEventArgs e) => Recompute();

    [RelayCommand]
    private void AddTerm()
    {
        if (!ConfirmLeaveEdit()) return;
        Term term;
        try
        {
            term = new Term(NewTermYear, NewTermSemester);
        }
        catch (ArgumentOutOfRangeException)
        {
            StatusMessage = "학년도와 학기를 확인하세요.";
            return;
        }
        _repo.AddTerm(term);
        ReloadTerms(term);
    }

    [RelayCommand]
    private void SaveSample()
    {
        var path = _dialogs.PickSavePath("학생명단_양식.xlsx", XlsxFilter);
        if (path is null) return;
        using (var file = File.Create(path)) RosterSampleWriter.Write(file);
        StatusMessage = $"샘플을 저장했습니다: {path}";
    }

    [RelayCommand]
    private void Import()
    {
        var path = _dialogs.PickOpenPath(XlsxFilter);
        if (path is null) return;
        try
        {
            using var file = File.OpenRead(path);
            _sheet = RosterXlsxReader.Read(file);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                       or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException
                                       or FormatException or InvalidCastException)
        {
            _sheet = null;
            ClearPreview();
            StatusMessage = $"명단 파일을 읽지 못했습니다: {ex.Message}";
            return;
        }
        SourceFileName = Path.GetFileName(path);
        Recompute();
    }

    [RelayCommand]
    private void RefreshPreview() => Recompute();

    [RelayCommand]
    private void RemovePrefix(PrefixRow? row)
    {
        if (row is not null) Prefixes.Remove(row);
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        if (SelectedTerm is null || EffectiveDiff() is not RosterDiff diff) return;
        var withdraw = Missing.Where(m => m.Withdraw && m.RenumberTo is null).Select(m => m.Entry.StudentId).ToHashSet();
        var needsDate = _termHadEntries && diff.Added.Count > 0 || diff.Changed.Any(c => c.IsReenrollment);
        var options = new RosterApplyOptions(withdraw, DateOnly.FromDateTime(WithdrawOn), needsDate ? DateOnly.FromDateTime(EnrollOn) : null);
        try
        {
            _repo.Apply(SelectedTerm, diff, options);
        }
        catch (RosterConflictException ex)
        {
            StatusMessage = ex.Message;
            ReloadEntries();
            Recompute();
            return;
        }
        StatusMessage = $"명단을 반영했습니다. 추가 {diff.Added.Count}명, 변경 {diff.Changed.Count}명, 전출 처리 {withdraw.Count}명.";
        _sheet = null;
        ClearPreview();
        ReloadEntries();
    }

    private bool CanApply() => _canApply;

    [RelayCommand]
    private void EditStudent(RosterEntry? entry)
    {
        EditProblem = null;
        Editing = entry is null ? null : new StudentEdit(entry);
    }

    [RelayCommand]
    private void CancelEdit()
    {
        Editing = null;
        EditProblem = null;
    }

    /// <summary>
    /// 고치던 학생을 두고 떠나도 되는지: 바뀐 것이 있으면 저장·버리기·머물기를 묻는다.
    /// 저장하지 못했거나 머물기를 고르면 false.
    /// </summary>
    public bool ConfirmLeaveEdit()
    {
        if (Editing is not StudentEdit e || !e.IsDirty)
        {
            Editing = null;
            EditProblem = null;
            return true;
        }
        switch (_dialogs.AskSaveDraft("학생 정보", $"{e.Original.StudentNumber} {e.Original.Name} 학생을 고치던 중입니다. 저장할까요?"))
        {
            case DraftChoice.Save:
                return SaveEdit(e);
            case DraftChoice.Discard:
                Editing = null;
                EditProblem = null;
                return true;
            default:
                return false;
        }
    }

    [RelayCommand]
    private void SaveStudent()
    {
        if (Editing is not StudentEdit e) return;
        if (e.Original.Term != SelectedTerm)
        {
            Editing = null;
            EditProblem = "다른 학기 학생이라 저장하지 않았습니다. 이 학기 명단에서 다시 고르세요.";
            return;
        }
        SaveEdit(e);
    }

    /// <summary>고친 학생을 그 학생의 학기 명단에 저장한다. 저장했으면 true.</summary>
    private bool SaveEdit(StudentEdit e)
    {
        var number = e.StudentNumber.Trim();
        var name = e.Name.Trim();
        var label = e.ClassLabel.Trim();
        static bool Small(string text, out int? value)
        {
            value = null;
            if (text.Trim().Length == 0) return true;
            if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) || n < 1) return false;
            value = n;
            return true;
        }
        var numbersOk = Small(e.Grade, out var grade) & Small(e.ClassNo, out var classNo) & Small(e.Number, out var no);
        EditProblem = number.Length == 0 || !number.All(char.IsAsciiDigit) ? "학번은 숫자로 적으세요."
            : name.Length == 0 ? "이름을 적으세요."
            : label.Length == 0 ? "학급을 적으세요."
            : !numbersOk ? "학년·반·번호는 1 이상의 숫자로 적거나 비워 두세요."
            : null;
        if (EditProblem is not null) return false;
        var after = e.Original with { StudentNumber = number, Name = name, Grade = grade, ClassNo = classNo, Number = no, ClassLabel = label };
        try
        {
            _repo.UpdateEntry(e.Original, after);
        }
        catch (Exception ex) when (ex is RosterConflictException or Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            EditProblem = ex is RosterConflictException ? ex.Message : $"저장하지 못했습니다: {ex.Message}";
            return false;
        }
        Editing = null;
        StatusMessage = $"{after.StudentNumber} {after.Name} 학생 정보를 고쳤습니다.";
        AfterRosterEdited();
        return true;
    }

    [RelayCommand]
    private void DeleteStudent(RosterEntry? entry)
    {
        if (entry is null) return;
        EditProblem = null;
        try
        {
            if (_repo.DeleteBlocker(entry) is string reason)
            {
                _dialogs.Notify("학생 삭제", reason);
                return;
            }
            var targets = _repo.TargetCount(entry);
            var message = $"{entry.StudentNumber} {entry.Name} 학생을 이 학기 명단에서 지울까요?"
                          + (targets > 0 ? $"\n\n과제 {targets}개의 대상 학생에서도 빠집니다." : "")
                          + "\n\n학교를 떠난 학생이면 지우지 말고 새 명단을 가져와 전출로 처리하세요.";
            if (!_dialogs.Confirm("학생 삭제", message)) return;
            _repo.DeleteEntry(entry);
        }
        catch (Exception ex) when (ex is RosterConflictException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException
                                       or IOException or UnauthorizedAccessException)
        {
            EditProblem = ex is RosterConflictException or InvalidOperationException ? ex.Message : $"지우지 못했습니다: {ex.Message}";
            return;
        }
        if (Editing?.Original.StudentId == entry.StudentId) Editing = null;
        StatusMessage = $"{entry.StudentNumber} {entry.Name} 학생을 명단에서 지웠습니다.";
        AfterRosterEdited();
    }

    /// <summary>명단을 직접 고친 뒤: 현재 명단을 다시 읽고, 가져온 파일이 있으면 미리보기 차이도 다시 계산한다.</summary>
    private void AfterRosterEdited()
    {
        ReloadEntries();
        if (_sheet is not null) Recompute();
    }

    /// <summary>기본 차이에 교사가 지정한 학번 이어 쓰기를 적용한다. 같은 새 행을 두 번 고르면 null.</summary>
    private RosterDiff? EffectiveDiff()
    {
        if (_baseDiff is null) return null;
        var pairs = Missing.Where(m => m.RenumberTo is not null).ToList();
        if (pairs.Select(p => p.RenumberTo).Distinct().Count() != pairs.Count) return null;
        var diff = _baseDiff;
        foreach (var p in pairs) diff = diff.Renumber(p.Entry, p.RenumberTo!);
        return diff;
    }

    private void Recompute()
    {
        DetachMissing();
        Preview.Clear();
        Issues.Clear();
        PrefixProblems.Clear();
        Missing.Clear();
        _baseDiff = null;
        _previewValid = false;
        _validRowCount = 0;
        HeaderProblem = null;
        DiffSummary = null;
        PairingProblem = null;
        NeedsEnrollDate = false;
        UpdateCanApply();
        if (_sheet is null) return;

        if (_sheet.MissingRequiredHeaders.Count > 0)
        {
            HeaderProblem = "필수 머리글이 없습니다: " + string.Join(", ", _sheet.MissingRequiredHeaders);
            return;
        }

        var validation = RosterValidator.Validate(_sheet.Rows, new StudentNumberRule(ClassPad, NumberPad));
        foreach (var issue in validation.Issues) Issues.Add(issue);

        var prefixes = Prefixes.Select(p => new PrefixMapping(p.Prefix, p.ClassLabel)).ToList();
        foreach (var problem in ClassAssigner.ValidatePrefixes(prefixes)) PrefixProblems.Add(problem);

        var assignments = ClassAssigner.Assign(validation.Rows, prefixes);
        var incoming = new List<IncomingRosterRow>();
        for (var i = 0; i < validation.Rows.Count; i++)
        {
            var row = validation.Rows[i];
            var assignment = assignments[i];
            Preview.Add(new PreviewRow(row.SourceRow, row.StudentNumber, row.Name, assignment.ClassLabel, row.StudentNumberComposed, assignment.Problem));
            if (assignment.ClassLabel is not null) incoming.Add(new IncomingRosterRow(row, assignment.ClassLabel));
        }

        if (SelectedTerm is null) return;
        var existing = _repo.Load(SelectedTerm);
        _termHadEntries = existing.Count > 0;
        _baseDiff = RosterDiff.Compute(existing, incoming);
        foreach (var missing in _baseDiff.Missing)
        {
            var choice = new MissingStudentChoice(missing, _baseDiff.Added);
            choice.PropertyChanged += OnMissingChoiceChanged;
            Missing.Add(choice);
        }

        _validRowCount = validation.Rows.Count;
        _previewValid = !validation.HasErrors && assignments.All(a => a.ClassLabel is not null) && PrefixProblems.Count == 0;
        UpdateCanApply();
    }

    private void OnMissingChoiceChanged(object? sender, PropertyChangedEventArgs e) => UpdateCanApply();

    private void UpdateCanApply()
    {
        var diff = _previewValid ? EffectiveDiff() : null;
        PairingProblem = _previewValid && _baseDiff is not null && diff is null ? "같은 새 학번 행을 두 학생에게 이어 쓸 수 없습니다." : null;
        if (diff is not null)
        {
            var withdrawals = Missing.Count(m => m.Withdraw && m.RenumberTo is null);
            DiffSummary = $"추가 {diff.Added.Count}명 · 변경 {diff.Changed.Count}명 · 그대로 {diff.Unchanged.Count}명 · 명단에서 빠짐 {diff.Missing.Count}명 (전출 처리 {withdrawals}명)";
            NeedsEnrollDate = _termHadEntries && diff.Added.Count > 0 || diff.Changed.Any(c => c.IsReenrollment);
        }
        var hasWork = _validRowCount > 0 || Missing.Any(m => m.Withdraw || m.RenumberTo is not null);
        _canApply = diff is not null && hasWork;
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private void DetachMissing()
    {
        foreach (var m in Missing) m.PropertyChanged -= OnMissingChoiceChanged;
    }

    private void ClearPreview()
    {
        DetachMissing();
        Preview.Clear();
        Issues.Clear();
        PrefixProblems.Clear();
        Missing.Clear();
        _baseDiff = null;
        _previewValid = false;
        _validRowCount = 0;
        HeaderProblem = null;
        DiffSummary = null;
        PairingProblem = null;
        SourceFileName = null;
        NeedsEnrollDate = false;
        UpdateCanApply();
    }

    private void ReloadTerms(Term? select)
    {
        Terms.Clear();
        foreach (var t in _repo.ListTerms()) Terms.Add(t);
        SelectedTerm = select ?? Terms.FirstOrDefault();
    }

    private void ReloadEntries()
    {
        Entries.Clear();
        if (SelectedTerm is not null)
            foreach (var e in _repo.Load(SelectedTerm)) Entries.Add(e);
        EntriesReloaded?.Invoke();
    }

    /// <summary>현재 명단을 다시 읽었다(반영·수정·삭제·학기 바꿈). 과제·연결 화면이 학급·대상 학생을 다시 읽게 한다.</summary>
    public event Action? EntriesReloaded;
}
