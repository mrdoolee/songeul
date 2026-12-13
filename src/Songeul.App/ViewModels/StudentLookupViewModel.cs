using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Songeul.App.Services;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Export;
using Songeul.Infrastructure.Lookup;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Xlsx;

namespace Songeul.App.ViewModels;

public sealed partial class LookupRow : ObservableObject
{
    public required RosterEntry Student { get; init; }
    public required LookupCode? Code { get; init; }
    public required string? WebAppUrl { get; init; }
    [ObservableProperty] private bool _isChecked;

    public bool Active => Code?.ActiveFor(WebAppUrl) == true && Code.NumberMatches(Student.StudentNumber);
    public string Caption => QrCards.Caption(Student);
    public string State => Active ? "링크 있음"
        : Code?.PendingCode is not null ? "등록 확인 필요(다시 발급)"
        : Code?.ActiveFor(WebAppUrl) == true ? "다시 발급 필요(학번 바뀜)"
        : Code?.IssuedFor(WebAppUrl) == true ? "다시 발급 필요(학번 확인 방식)"
        : Code is { Active: true } ? "다른 배포의 링크"
        : Code?.RevokedAt is not null ? "폐기됨" : "링크 없음";
    public string Tone => Active ? "ok" : Code is { Active: true } || Code?.RevokedAt is not null ? "danger" : "neutral";
    public string Withdrawn => Student.WithdrawnOn is DateOnly d ? $"전출 {d:yyyy-MM-dd}" : "";
}

/// <summary>학생 페이지에 보일 과제 한 줄: 과제와 보이기(바꾸면 바로 저장).</summary>
public sealed partial class LayoutRow(Assignment assignment, bool visible, Action changed) : ObservableObject
{
    public Assignment Assignment { get; } = assignment;
    [ObservableProperty] private bool _isVisible = visible;
    public string Caption => $"{Assignment.AssignedOn:yyyy-MM-dd}  {Assignment.Name}";

    partial void OnIsVisibleChanged(bool value) => changed();
}

/// <summary>학생 조회 설정, 개인 링크 발급·갱신·폐기, QR 카드 인쇄, 과제별 제출 현황 전송.</summary>
public sealed partial class StudentLookupViewModel : ObservableObject
{
    public const string UrlKey = "gas-webapp-url";
    public const string TokenKey = "gas-teacher-token";

    /// <summary>학급 고르기의 맨 앞 선택지: 모든 학급의 학생을 학급 이름과 함께 보인다.</summary>
    public const string AllClasses = "전체";

    private const string XlsxFilter = "Excel 통합 문서 (*.xlsx)|*.xlsx";
    private const string HwpxFilter = "한/글 문서 (*.hwpx)|*.hwpx";

    private readonly RosterRepository _roster;
    private readonly LookupRepository _codes;
    private readonly StudentLookupService _service;
    private readonly SecretStore _secrets;
    private readonly IFileDialogService _dialogs;
    private readonly IPrintPreview _print;
    private readonly HwpxExporter? _hwpx;

    /// <summary>Refresh가 학급 목록을 다시 채우는 동안 콤보 상자가 바꾸는 선택에 반응하지 않는다.</summary>
    private bool _refreshing;

    public ObservableCollection<LookupRow> Students { get; } = [];
    public ObservableCollection<string> Classes { get; } = [];

    /// <summary>교사용 제출 현황표(행: 과제, 열: 고른 학급의 학생). 열 이름은 c0, c1…, 머리글은 Caption.</summary>
    [ObservableProperty] private System.Data.DataView? _statusTable;

    /// <summary>학생 페이지에 보일 과제(위에서부터 학생 페이지 순서).</summary>
    public ObservableCollection<LayoutRow> LayoutRows { get; } = [];

    [ObservableProperty] private Term? _term;
    [ObservableProperty] private Assignment? _assignment;
    [ObservableProperty] private string? _selectedClass = AllClasses;
    [ObservableProperty] private string? _webAppUrl;
    [ObservableProperty] private string? _connectionText;
    [ObservableProperty] private bool _confirmRegenerate;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private string? _pushState;

    public StudentLookupViewModel(RosterRepository roster, LookupRepository codes, StudentLookupService service, SecretStore secrets, IFileDialogService dialogs, IPrintPreview print,
        HwpxExporter? hwpx = null)
    {
        _hwpx = hwpx;
        _roster = roster;
        _codes = codes;
        _service = service;
        _secrets = secrets;
        _dialogs = dialogs;
        _print = print;
        WebAppUrl = _secrets.Get(UrlKey);
    }

    public bool HasToken => _secrets.Get(TokenKey) is not null;

    partial void OnTermChanged(Term? value)
    {
        Refresh();
        RefreshLayout();
    }

    /// <summary>과제 목록이 바뀌었을 때(만들기·지우기) 다시 읽는다.</summary>
    public void RefreshLayout()
    {
        LayoutRows.Clear();
        if (Term is not Term t) return;
        foreach (var e in _service.Layout(t)) LayoutRows.Add(new LayoutRow(e.Assignment, e.Visible, SaveLayout));
    }

    private void SaveLayout()
    {
        if (Term is not Term t) return;
        _service.SaveLayout(t, LayoutRows.Select(r => new LayoutEntry(r.Assignment, r.IsVisible)).ToList());
        BuildStatusTable(t);
    }

    /// <summary>고른 학급. ‘전체’(또는 아직 고르지 않음)면 null.</summary>
    private string? ClassFilter => SelectedClass is null || SelectedClass == AllClasses ? null : SelectedClass;

    /// <summary>제출 현황표를 다시 만든다. ‘전체’면 모든 학급의 학생을 학급 이름과 함께 보인다.</summary>
    private void BuildStatusTable(Term t)
    {
        var students = Students.Select(s => s.Student).ToList();
        var table = new System.Data.DataTable();
        table.Columns.Add(new System.Data.DataColumn("a") { Caption = "과제" });
        for (var i = 0; i < students.Count; i++)
        {
            var s = students[i];
            var head = $"{(s.Number is int n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : s.StudentNumber)} {s.Name}";
            table.Columns.Add(new System.Data.DataColumn("c" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)) { Caption = ClassFilter is null ? $"{s.ClassLabel} {head}" : head });
        }
        foreach (var row in _service.StatusGrid(t, students))
        {
            var values = new object[students.Count + 1];
            values[0] = row.Visible ? row.Assignment.Name : row.Assignment.Name + " (숨김)";
            for (var i = 0; i < row.Cells.Count; i++) values[i + 1] = row.Cells[i];
            table.Rows.Add(values);
        }
        StatusTable = table.DefaultView;
    }

    /// <summary>지금 보이는 제출 현황표(고른 학급, 학생당 한 행)를 내보낼 표로.</summary>
    private (ExportTable Table, string Stem)? StatusExport()
    {
        if (Term is not Term t) return null;
        var students = Students.Select(s => s.Student).ToList();
        var scope = ClassFilter ?? "전체";
        var stem = AssignmentFolders.SafeName($"{t.SchoolYear}-{t.Semester}_제출현황_{scope}");
        return (StudentLookupService.StatusExportTable("제출 현황", students, _service.StatusGrid(t, students), withClass: ClassFilter is null), stem);
    }

    [RelayCommand]
    private void ExportStatusXlsx()
    {
        Problem = null;
        if (StatusExport() is not var (table, stem)) return;
        if (table.Rows.Count <= 1) { Problem = "내보낼 학생이 없습니다."; return; }
        var path = _dialogs.PickSavePath(stem + ".xlsx", XlsxFilter);
        if (path is null) return;
        try
        {
            TableXlsxWriter.Write(path, [table]);
            StatusMessage = $"제출 현황표를 저장했습니다: {System.IO.Path.GetFileName(path)}";
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Problem = "저장하지 못했습니다: " + ex.Message;
        }
    }

    [RelayCommand]
    private async Task ExportStatusHwpx()
    {
        Problem = null;
        if (StatusExport() is not var (table, stem) || Term is not Term t) return;
        if (table.Rows.Count <= 1) { Problem = "내보낼 학생이 없습니다."; return; }
        if (_hwpx is null || !_hwpx.Available) { Problem = "HWPX 변환기(rhwp)를 찾을 수 없습니다. 앱을 다시 설치하세요."; return; }
        var path = _dialogs.PickSavePath(stem + ".hwpx", HwpxFilter);
        if (path is null) return;
        IsBusy = true;
        try
        {
            var title = $"{t} 제출 현황 ({ClassFilter ?? "전체 학급"})";
            Problem = await _hwpx.WriteTableAsync(path, title, table, [StudentLookupService.StatusLegend], landscape: true, CancellationToken.None);
            if (Problem is null) StatusMessage = $"제출 현황표를 저장했습니다: {System.IO.Path.GetFileName(path)}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void MoveUp(LayoutRow? row) => Move(row, -1);

    [RelayCommand]
    private void MoveDown(LayoutRow? row) => Move(row, +1);

    private void Move(LayoutRow? row, int by)
    {
        if (row is null) return;
        var from = LayoutRows.IndexOf(row);
        var to = from + by;
        if (from < 0 || to < 0 || to >= LayoutRows.Count) return;
        LayoutRows.Move(from, to);
        SaveLayout();
    }

    /// <summary>학생 페이지에 보일 과제와 순서를 시트에 보낸다.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task PushLayout()
    {
        Problem = null;
        if (Term is not Term t) return;
        if (Settings() is not var (url, token)) return;
        var shown = LayoutRows.Count(r => r.IsVisible);   // 보내는 동안에는 편집을 막는다(IsNotBusy)
        IsBusy = true;
        try
        {
            Problem = await CurrentScriptProblem(url, token) ?? await _service.PushLayoutAsync(url, token, t, CancellationToken.None);
            if (Problem is null)
            {
                StatusMessage = $"학생 페이지에 과제 {shown}개를 이 순서로 보입니다.";
                await FlushRemovals(url, token);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
    /// <summary>
    /// 웹 앱 코드가 이 앱과 같은 버전인지 확인한다. 예전 코드는 학번 확인·답을 모르는데도 요청은 받아들이므로,
    /// 링크 발급·현황 전송·반영 전에 막는다. 문제가 없으면 null.
    /// </summary>
    private async Task<string?> CurrentScriptProblem(string url, string token)
    {
        var r = await _service.PingAsync(url, token, CancellationToken.None);
        if (!r.Ok) return r.Error;
        var version = r.Body?["version"] is { } v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number ? v.GetValue<int>() : 0;
        return version < GasScript.Version ? UpdateScript : null;
    }

    public bool IsNotBusy => !IsBusy;

    /// <summary>
    /// 앱에서 지우는 과제의 현황·답을 시트에서도 지운다. 먼저 지울 목록에 남기고(앱을 닫거나 실패해도 남음) 바로 지워 본다.
    /// 실패하면 알리고, 연결 확인·현황 전송·반영 때 다시 지운다.
    /// </summary>
    public void QueueRemoval(Assignment a)
    {
        // 학생 조회를 연결한 적이 없으면 시트에 보낸 것도 없다. 실패하면 예외로 과제 삭제를 멈춘다.
        if (_secrets.Get(UrlKey) is string url) _service.QueueRemoval(a, url);
    }

    /// <summary>QueueRemoval로 남긴 과제를 바로 지워 본다(과제를 지운 뒤 부른다).</summary>
    public async Task RemoveAssignmentAsync(Assignment a)
    {
        if (_secrets.Get(UrlKey) is not string url || _secrets.Get(TokenKey) is not string token) return;
        var error = await _service.FlushRemovalsAsync(url, token, CancellationToken.None);
        StatusMessage = error is null
            ? $"‘{a.Name}’ 현황과 답을 학생 조회 시트에서도 지웠습니다."
            : $"‘{a.Name}’ 현황을 학생 조회 시트에서 아직 지우지 못했습니다({error}). 다음에 연결 확인이나 현황 전송을 할 때 다시 지웁니다.";
    }

    /// <summary>지울 목록에 남은 과제를 시트에서 지운다(실패해도 다음 작업은 이어 간다).</summary>
    private async Task FlushRemovals(string url, string token)
    {
        if (!_service.HasPendingRemovals(url)) return;
        if (await _service.FlushRemovalsAsync(url, token, CancellationToken.None) is string error)
            StatusMessage = $"지운 과제 일부를 학생 조회 시트에서 아직 지우지 못했습니다({error}).";
    }

    partial void OnSelectedClassChanged(string? value)
    {
        if (!_refreshing) Refresh();
    }
    partial void OnAssignmentChanged(Assignment? value) => UpdatePushState();

    public void Refresh()
    {
        Students.Clear();
        if (Term is not Term t) return;
        var all = _roster.Load(t);
        var classes = all.Select(s => s.ClassLabel).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Prepend(AllClasses).ToList();
        _refreshing = true;
        try
        {
            var keep = SelectedClass;
            if (!Classes.SequenceEqual(classes))
            {
                Classes.Clear();
                foreach (var c in classes) Classes.Add(c);
            }
            // 고른 학급이 없어졌거나 아직 고르지 않았으면 ‘전체’로 둔다.
            SelectedClass = keep is not null && Classes.Contains(keep) ? keep : AllClasses;
        }
        finally
        {
            _refreshing = false;
        }
        var filter = ClassFilter;
        var codes = _codes.List(t).ToDictionary(c => c.StudentId);
        foreach (var s in ResultExport.Ordered(all).Where(s => filter is null || s.ClassLabel == filter))
            Students.Add(new LookupRow { Student = s, Code = codes.GetValueOrDefault(s.StudentId), WebAppUrl = _secrets.Get(UrlKey) });
        UpdatePushState();
        BuildStatusTable(t);
    }

    private void UpdatePushState()
    {
        if (Assignment is not Assignment a) { PushState = "2단계에서 과제를 고르세요."; return; }
        try
        {
            PushState = _service.HasUnsentChanges(_secrets.Get(UrlKey), a) ? $"‘{a.Name}’에 보내지 않은 변경이 있습니다." : $"‘{a.Name}’ 현황은 최신으로 보냈습니다.";
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            PushState = ex.Message;
        }
    }

    private (string Url, string Token)? Settings()
    {
        var url = _secrets.Get(UrlKey);
        var token = _secrets.Get(TokenKey);
        if (url is null || token is null)
        {
            Problem = "① 학생 조회 연결을 먼저 마치세요.";
            return null;
        }
        return (url, token);
    }

    public const string CopyFirst = "먼저 [코드 복사]로 받은 코드를 Apps Script에 붙여 넣고 웹 앱으로 배포하세요.";

    /// <summary>같은 배포를 새 코드로 바꾸는 방법(웹 앱 주소와 학생 링크는 그대로).</summary>
    public const string UpdateSteps = "편집기의 코드 파일이 여러 개면 하나만 남기고 지운 뒤, 그 파일의 내용을 모두 바꿔 붙여 넣고 저장하세요. "
                                      + "그다음 [배포] → [배포 관리] → 연필 아이콘 → 버전 ‘새 버전’ → [배포]를 누르세요. 웹 앱 주소는 그대로입니다.";

    public const string UpdateScript = "Apps Script 코드가 예전 버전입니다. [코드 복사]를 누르고, " + UpdateSteps;

    /// <summary>
    /// 교사가 붙여 넣을 Apps Script 코드를 복사한다. 교사 토큰은 처음 한 번 만들어 이 PC에 저장하고,
    /// 다시 복사할 때도 같은 토큰을 쓴다(코드를 고쳐 붙여 넣어도 연결과 학생 링크가 그대로).
    /// </summary>
    [RelayCommand]
    private void CopyCode()
    {
        Problem = null;
        var token = _secrets.Get(TokenKey);
        if (token is null || !GasScript.IsToken(token))
        {
            token = GasScript.NewToken();
            _secrets.Set(TokenKey, token);
        }
        _dialogs.CopySecret(GasScript.Build(token));
        OnPropertyChanged(nameof(HasToken));
        StatusMessage = "코드를 복사했습니다. Apps Script 편집기에 붙여 넣으세요.";
    }

    /// <summary>
    /// 교사 토큰을 새로 만들고 새 코드를 복사한다(코드가 새어 나갔을 때). 새 코드를 붙여 넣고 같은 배포를 새 버전으로
    /// 바꾸면 웹 앱 주소와 학생 링크는 그대로이고, 예전 토큰은 더 쓸 수 없다.
    /// </summary>
    [RelayCommand]
    private void RotateToken()
    {
        Problem = null;
        if (!_dialogs.Confirm("교사 토큰 새로 만들기",
                "새 토큰이 든 코드를 복사합니다. Apps Script에 다시 붙여 넣고 [배포 관리]에서 새 버전으로 배포하기 전까지는 연결이 끊깁니다. "
                + "같은 프로젝트에 다른 배포가 있으면 예전 토큰을 계속 받으니 [배포 관리]에서 보관 처리하세요. 계속할까요?"))
            return;
        var token = GasScript.NewToken();
        _secrets.Set(TokenKey, token);
        _dialogs.CopySecret(GasScript.Build(token));
        ConnectionText = "새 토큰이 든 코드를 복사했습니다. " + UpdateSteps;
    }

    [RelayCommand]
    private void OpenEditor() => _dialogs.OpenLink(GasScript.EditorUrl);

    /// <summary>연결 확인 결과 문구. 웹 앱 코드가 앱보다 예전 버전이면 바꾸는 방법을 알린다.</summary>
    private static string Describe(GasResult r, string connected)
    {
        if (!r.Ok) return r.Error ?? "알 수 없는 오류";
        var version = r.Body?["version"] is { } v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number ? v.GetValue<int>() : 0;
        return version < GasScript.Version ? connected + " · " + UpdateScript : connected;
    }

    /// <summary>새 주소로 먼저 연결을 확인하고, 성공했을 때만 저장한다.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task SaveSettings()
    {
        Problem = null;
        var url = WebAppUrl?.Trim();
        var token = _secrets.Get(TokenKey);
        if (token is null) { ConnectionText = CopyFirst; return; }
        if (!GasClient.IsWebAppUrl(url, out var uri)) { ConnectionText = "웹 앱 주소는 https://script.google.com/macros/s/…/exec 형식이어야 합니다."; return; }
        url = uri.AbsoluteUri;   // 호스트 대소문자 등 표기가 달라도 같은 배포는 같은 주소로 저장한다
        IsBusy = true;
        try
        {
            // 새 주소에는 토큰을 보내기 전에 같은 토큰을 가진 코드인지 먼저 확인한다.
            if (await _service.VerifyAsync(url!, token, CancellationToken.None) is string notOurs) { ConnectionText = notOurs; return; }
            var r = await _service.PingAsync(url!, token, CancellationToken.None);
            if (!r.Ok) { ConnectionText = r.Error; return; }
            var old = _secrets.Get(UrlKey);
            // 같은 배포를 다르게 적은 주소면 저장된 주소를 그대로 둔다(학생 링크가 저장된 주소 기준으로 묶여 있다).
            if (old is not null && GasClient.IsWebAppUrl(old, out var oldUri) && oldUri.AbsoluteUri == url) url = old;
            var changed = old is not null && LookupRepository.DeploymentKey(old) != LookupRepository.DeploymentKey(url!);
            _secrets.Set(UrlKey, url);
            WebAppUrl = url;
            await FlushRemovals(url!, token);
            ConnectionText = Describe(r, changed
                ? "연결됨 · 배포가 바뀌어 학생 링크를 다시 발급해야 합니다. 예전 배포는 Apps Script [배포 관리]에서 보관 처리하세요(그대로 두면 예전 링크가 계속 열립니다)."
                : "연결됨");
        }
        finally
        {
            IsBusy = false;
        }
        OnPropertyChanged(nameof(HasToken));
        Refresh();
    }

    private bool NotBusy() => !IsBusy;

    partial void OnIsBusyChanged(bool value)
    {
        SaveSettingsCommand.NotifyCanExecuteChanged();
        IssueMissingCommand.NotifyCanExecuteChanged();
        RegenerateCommand.NotifyCanExecuteChanged();
        RevokeCommand.NotifyCanExecuteChanged();
        PushStatusCommand.NotifyCanExecuteChanged();
        PrintCardsCommand.NotifyCanExecuteChanged();
        PushLayoutCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsNotBusy));
    }

    [RelayCommand]
    private async Task TestConnection()
    {
        Problem = null;
        if (Settings() is not var (url, token)) return;
        var r = await _service.PingAsync(url, token, CancellationToken.None);
        ConnectionText = Describe(r, "연결됨");
        if (r.Ok) await FlushRemovals(url, token);
    }

    /// <summary>보이는 학생(고른 학급)을 모두 체크한다.</summary>
    [RelayCommand]
    private void CheckAll()
    {
        foreach (var s in Students) s.IsChecked = true;
    }

    [RelayCommand]
    private void UncheckAll()
    {
        foreach (var s in Students) s.IsChecked = false;
    }

    private List<LookupRow> Chosen() => Students.Where(s => s.IsChecked).ToList() is { Count: > 0 } c ? c : [.. Students];

    /// <summary>링크가 없는 학생(체크하면 체크한 학생 중 링크 없는 학생)에게 링크를 만든다.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task IssueMissing() => Issue(Chosen().Where(r => !r.Active).ToList(), "발급");

    /// <summary>체크한 학생의 링크를 새로 만든다. 성공하면 이전 링크와 QR 카드는 더 이상 쓸 수 없다.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private Task Regenerate()
    {
        var rows = Students.Where(s => s.IsChecked).ToList();
        if (rows.Count == 0) { Problem = "갱신할 학생을 체크하세요."; return Task.CompletedTask; }
        if (!ConfirmRegenerate) { Problem = "갱신하면 이전 링크와 이미 나눠 준 QR 카드가 모두 무효가 됩니다. 확인란을 체크한 뒤 다시 누르세요."; return Task.CompletedTask; }
        ConfirmRegenerate = false;
        return Issue(rows, "갱신");
    }

    private async Task Issue(IReadOnlyList<LookupRow> rows, string verb)
    {
        Problem = null;
        if (Settings() is not var (url, token)) return;
        IsBusy = true;
        if (await CurrentScriptProblem(url, token) is string old)
        {
            Problem = old;
            IsBusy = false;
            return;
        }
        var failed = new List<string>();
        try
        {
            foreach (var row in rows)
                if (await _service.IssueAsync(url, token, row.Student, CancellationToken.None) is string error)
                    failed.Add($"{row.Student.Name}: {error}");
        }
        finally
        {
            IsBusy = false;
        }
        StatusMessage = $"링크 {rows.Count - failed.Count}개를 {verb}했습니다.";
        Problem = failed.Count == 0 ? null : string.Join("\n", failed.Take(5));
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task Revoke()
    {
        Problem = null;
        // 폐기는 지금 배포에 등록된 링크만 한다(다른 배포의 링크는 그 배포를 지워야 함께 무효가 된다).
        var rows = Students.Where(s => s.IsChecked && (s.Code?.IssuedFor(s.WebAppUrl) == true || s.Code?.PendingCode is not null)).ToList();
        if (Students.Any(s => s.IsChecked && s.Code is { Active: true, PendingCode: null } && !s.Code.IssuedFor(s.WebAppUrl)))
            Problem = "다른 배포의 링크는 여기서 폐기할 수 없습니다. 이전 Apps Script 배포를 삭제하면 함께 무효가 됩니다.";
        if (rows.Count == 0) { Problem ??= "폐기할 학생을 체크하세요."; return; }
        if (Settings() is not var (url, token)) return;
        IsBusy = true;
        var failed = new List<string>();
        try
        {
            foreach (var row in rows)
                if (await _service.RevokeAsync(url, token, row.Student, CancellationToken.None) is string error)
                    failed.Add($"{row.Student.Name}: {error}");
        }
        finally
        {
            IsBusy = false;
        }
        StatusMessage = $"링크 {rows.Count - failed.Count}개를 폐기했습니다." + (failed.Count > 0 ? $" {failed.Count}개는 폐기하지 못했습니다." : "");
        Problem = failed.Count == 0 ? null : string.Join("\n", failed.Take(5));
        Refresh();
    }

    [RelayCommand]
    private void CopyLink(LookupRow? row)
    {
        if (row is not { Active: true } || _secrets.Get(UrlKey) is not string url) { Problem = "이 학생은 이 배포에 유효한 링크가 없습니다."; return; }
        // 링크는 학번과 함께 학생 화면을 여는 열쇠라 클립보드 기록·클라우드 동기화에서 뺀다.
        _dialogs.CopySecret(StudentLookupService.Link(url, row.Code!.Code!));
        StatusMessage = $"{row.Student.Name} 학생의 링크를 복사했습니다.";
    }

    /// <summary>체크한 학생(없으면 보이는 학생 전체)의 QR 카드를 번호순으로 A4 2×5에 배치해 미리 본다.</summary>
    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void PrintCards()
    {
        Problem = null;
        if (_secrets.Get(UrlKey) is not string url) { Problem = "웹 앱 주소를 먼저 저장하세요."; return; }
        var rows = Chosen();
        var missing = rows.Count(r => !r.Active);
        var cards = rows.Where(r => r.Active).Select(r => new QrCard(r.Student, StudentLookupService.Link(url, r.Code!.Code!))).ToList();
        if (cards.Count == 0) { Problem = "링크가 있는 학생이 없습니다. 먼저 링크를 발급하세요."; return; }
        _print.Show(QrCards.Build(cards), $"조회 카드 {cards.Count}장");
        StatusMessage = missing > 0 ? $"링크가 없는 {missing}명은 빼고 카드를 만들었습니다." : $"카드 {cards.Count}장을 만들었습니다.";
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task PushStatus()
    {
        Problem = null;
        if (Assignment is not Assignment a) { Problem = "2단계에서 과제를 고르세요."; return; }
        if (Settings() is not var (url, token)) return;
        IsBusy = true;
        try
        {
            // 과제 순서·보이기를 먼저 반영하고(숨긴 과제의 답이 잠깐이라도 보이지 않게), 성공했을 때만 현황과 답을 보낸다.
            Problem = await CurrentScriptProblem(url, token)
                      ?? await _service.PushLayoutAsync(url, token, a.Term, CancellationToken.None)
                      ?? await _service.PushStatusAsync(url, token, a, CancellationToken.None);
            if (Problem is null)
            {
                StatusMessage = $"‘{a.Name}’ 제출 현황을 보냈습니다.";
                await FlushRemovals(url, token);
            }
        }
        finally
        {
            IsBusy = false;
        }
        UpdatePushState();
    }
}
