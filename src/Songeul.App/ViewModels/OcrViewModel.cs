using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Songeul.App.Services;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Matching;
using Songeul.Core.Ocr;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.ViewModels;

/// <summary>답안 OCR 화면의 쪽 한 줄: 제출 상태(학생 연결)와 OCR 상태를 따로 보인다.</summary>
public sealed partial class OcrPageRow : ObservableObject
{
    public required ScanPage Page { get; init; }
    public required int SubmissionIndex { get; init; }
    public required int PageInSubmission { get; init; }
    public required string SubmissionLabel { get; init; }
    public required string SubmissionTone { get; init; }

    [ObservableProperty] private PageRedaction? _redaction;
    [ObservableProperty] private bool _redactionCurrent;
    [ObservableProperty] private OcrPageState? _runState;
    [ObservableProperty] private string? _runError;
    [ObservableProperty] private PageOcrResult? _result;
    [ObservableProperty] private bool _isChecked;

    /// <summary>‘미확인 · 실패 쪽 다시 보내기’에서 고른 쪽(제거본 확인의 체크와 따로 둔다).</summary>
    [ObservableProperty] private bool _retryChecked;

    /// <summary>모든 실행 중 가장 최근 상태(옮긴 쪽 제외).</summary>
    public OcrPageState? LatestState { get; init; }

    /// <summary>보냈지만 응답을 확인하지 못한 쪽(다시 보내면 사용량이 또 들 수 있음).</summary>
    public bool IsUnknown => Result is null && LatestState == OcrPageState.Unknown;

    public string Title => $"제출 건 {SubmissionIndex} · {PageInSubmission}쪽";

    public string RedactionLabel => Redaction is null ? "제거본 없음"
        : !RedactionCurrent ? "다시 만들기 필요"
        : Redaction.Held ? "전송 보류"
        : Redaction.Approved ? "승인됨" : "확인 필요";

    public string RedactionTone => Redaction is null || !RedactionCurrent ? "warn"
        : Redaction.Held ? "neutral" : Redaction.Approved ? "ok" : "warn";

    public bool CanSend => Redaction is { Approved: true, Held: false } && RedactionCurrent;

    public string OcrLabel => RunState switch
    {
        OcrPageState.Pending => "보낼 차례",
        OcrPageState.Sending => "보내는 중",
        OcrPageState.Waiting => "잠시 대기",
        OcrPageState.Done => "완료",
        OcrPageState.Failed => "실패",
        OcrPageState.Unknown => "결과 미확인",
        OcrPageState.Moved => Result is null ? "다른 실행으로 옮김" : "완료",
        _ => Result is null ? "OCR 전" : "완료",
    };

    public string OcrTone => RunState switch
    {
        OcrPageState.Failed => "danger",
        OcrPageState.Unknown => "danger",
        OcrPageState.Waiting or OcrPageState.Sending or OcrPageState.Pending => "info",
        _ => Result is null ? "neutral" : "ok",
    };

    partial void OnRedactionChanged(PageRedaction? value) => Notify();
    partial void OnRedactionCurrentChanged(bool value) => Notify();
    partial void OnRunStateChanged(OcrPageState? value) => Notify();
    partial void OnResultChanged(PageOcrResult? value) => Notify();

    private void Notify()
    {
        OnPropertyChanged(nameof(RedactionLabel));
        OnPropertyChanged(nameof(RedactionTone));
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(OcrLabel));
        OnPropertyChanged(nameof(OcrTone));
    }
}

public sealed record EngineOption(EngineKind Kind)
{
    public string Label => EngineCatalog.Label(Kind);
}

public sealed record EffortOption(string? Value)
{
    public string Label => Value ?? "모델 기본값";
}

/// <summary>실행 중 실시간 완료 내역 한 줄.</summary>
public sealed record LiveEntry(DateTime At, string Title, string Student, string State, string Tone, string? Message)
{
    public string Time => At.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record RunView(OcrRun Run, int Done, int Total, int Unknown, int Failed)
{
    public string Title => $"{Run.CreatedAt:M/d HH:mm} · {EngineCatalog.Label(Run.Settings.Engine)}";
    public string Detail => $"{(Run.Settings.Model.Length == 0 ? "기본 모델" : Run.Settings.Model)} · 강도 {Run.Settings.Effort ?? "기본"} · 완료 {Done}/{Total}"
                            + (Unknown > 0 ? $" · 결과 미확인 {Unknown}" : "") + (Failed > 0 ? $" · 실패 {Failed}" : "");
    public string StatusLabel => Run.Status switch
    {
        OcrRunStatus.Running => "진행 중",
        OcrRunStatus.Paused => "일시정지",
        _ => "끝남",
    };
}

/// <summary>
/// 개인정보 제거본 확인·승인, 엔진·모델·강도 선택, 모델 학습 미사용 확인, OCR 실행·일시정지·재개, 결과 미확인 쪽 선택 재시도.
/// </summary>
public sealed partial class OcrViewModel : ObservableObject
{
    public const string GeminiKeyName = "gemini-api-key";

    /// <summary>실행이 끝나거나 멈춘 뒤(파일 정리 등).</summary>
    public event Action<Assignment>? RunFinished;

    private readonly AssignmentRepository _assignments;
    private readonly RosterRepository _roster;
    private readonly LinkRepository _links;
    private readonly OcrRepository _ocr;
    private readonly RedactionService _redactions;
    private readonly OcrRunner _runner;
    private readonly Func<EngineKind, IOcrEngine> _engines;
    private readonly DataUseGate _gate;
    private readonly SecretStore _secrets;
    private readonly IFileDialogService _dialogs;
    private readonly string _workRoot;
    private readonly ITerminalLauncher _terminal;
    private readonly Func<EngineKind, string?> _locateCli;
    private CancellationTokenSource? _runCancel;

    public ObservableCollection<OcrPageRow> Pages { get; } = [];
    public ObservableCollection<RunView> Runs { get; } = [];

    /// <summary>고른 실행에서 결과가 오지 않았거나 실패한 쪽(학생과 함께 보여 다시 보낼 쪽을 고른다).</summary>
    public ObservableCollection<OcrPageRow> RetryRows { get; } = [];

    /// <summary>실행 중 실시간 완료 내역(최근 것이 위).</summary>
    public ObservableCollection<LiveEntry> LiveLog { get; } = [];

    /// <summary>지금 실행의 진행: 끝난 쪽(완료) / 보낼 쪽 전체, 실패·결과 미확인 수, 지금 보내는 쪽.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveText))]
    private int _liveDone;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveText))]
    private int _liveTotal;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveText))]
    private int _liveFailed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LiveText))]
    private int _liveUnknown;

    [ObservableProperty] private string? _liveCurrent;

    /// <summary>실시간 진행을 보이는 과제(다른 과제를 보고 있으면 숨긴다).</summary>
    private Guid? _liveAssignmentId;

    /// <summary>실행을 시작할 때 쪽마다의 이름표(화면 목록을 다시 만들어도 내역에 학생이 남게)와 이 실행 안 상태.</summary>
    private Dictionary<Guid, (string Title, string Student)> _liveLabels = [];
    private Dictionary<Guid, OcrPageState> _liveStates = [];

    public bool ShowLive => _liveAssignmentId is Guid id && Assignment?.Id == id && LiveTotal > 0;

    partial void OnLiveTotalChanged(int value) => OnPropertyChanged(nameof(ShowLive));

    public string LiveText => LiveTotal == 0 ? "" : $"완료 {LiveDone} / {LiveTotal}쪽"
        + (LiveFailed > 0 ? $" · 실패 {LiveFailed}" : "") + (LiveUnknown > 0 ? $" · 결과 미확인 {LiveUnknown}" : "");
    public ObservableCollection<EngineModel> Models { get; } = [];
    public ObservableCollection<EffortOption> Efforts { get; } = [];
    public IReadOnlyList<EngineOption> EngineOptions { get; } = [new(EngineKind.Claude), new(EngineKind.Codex), new(EngineKind.Gemini)];

    [ObservableProperty] private Assignment? _assignment;
    [ObservableProperty] private OcrPageRow? _selectedPage;
    [ObservableProperty] private EngineOption? _selectedEngine;
    [ObservableProperty] private EngineModel? _selectedModel;
    [ObservableProperty] private EffortOption? _selectedEffort;
    [ObservableProperty] private RunView? _selectedRun;
    [ObservableProperty] private string? _accountText;
    [ObservableProperty] private string? _accountProblem;
    [ObservableProperty] private string? _accountFingerprint;
    [ObservableProperty] private bool _needsDataUseConfirmation;
    [ObservableProperty] private bool _dataUseChecked;
    [ObservableProperty] private string? _geminiKeyInput;
    [ObservableProperty] private bool _acknowledgeDuplicateUsage;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private string _summary = "";

    /// <summary>고른 엔진의 CLI 실행 파일(Claude·Codex). 없으면 null. [계정 확인]·[로그인]을 누를 때마다 다시 찾는다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CliText))]
    private string? _cliPath;

    public OcrViewModel(AssignmentRepository assignments, RosterRepository roster, LinkRepository links, OcrRepository ocr,
        RedactionService redactions, OcrRunner runner, Func<EngineKind, IOcrEngine> engines, DataUseGate gate,
        SecretStore secrets, IFileDialogService dialogs, string workRoot,
        ITerminalLauncher? terminal = null, Func<EngineKind, string?>? locateCli = null)
    {
        _terminal = terminal ?? new TerminalLauncher();
        _locateCli = locateCli ?? EngineSetup.Locate;
        _assignments = assignments;
        _roster = roster;
        _links = links;
        _ocr = ocr;
        _redactions = redactions;
        _runner = runner;
        _engines = engines;
        _gate = gate;
        _secrets = secrets;
        _dialogs = dialogs;
        _workRoot = workRoot;
    }

    public string? SelectedPreviewPath => SelectedPage?.Redaction?.RedactedPath;

    public IReadOnlyList<NormalizedRect> SelectedExtraRects => SelectedPage?.Redaction?.ExtraRects ?? [];

    public string DataUseHelp => SelectedEngine?.Kind switch
    {
        EngineKind.Claude => "claude.ai → 설정 → 개인정보에서 ‘Claude 개선에 도움’(모델 개선)을 끈 계정인지 확인하세요.\n"
                             + "로컬 세션 기록: 앱은 Claude Code를 세션 저장 없이(--no-session-persistence) 실행해 이 PC에 대화 기록을 남기지 않습니다. 이는 Anthropic 서버의 데이터 보존·학습 설정과는 별개입니다.",
        EngineKind.Codex => "chatgpt.com → 설정 → 데이터 제어에서 ‘모두를 위한 모델 개선’을 끈 계정인지 확인하세요. Codex는 ChatGPT의 이 설정을 따릅니다.\n"
                            + "로컬 세션 기록: 앱은 Codex를 임시 세션(--ephemeral)으로 실행해 이 PC에 세션 파일을 남기지 않습니다. 이는 OpenAI 서버의 보존·학습 설정과는 별개입니다.",
        EngineKind.Gemini => "결제 계정이 연결된 Google Cloud 프로젝트의 API 키여야 입력·출력이 제품 개선에 쓰이지 않습니다. 무료 등급 키는 쓰지 마세요.",
        _ => "엔진을 고르세요.",
    };

    public string? DataUseLink => SelectedEngine?.Kind switch
    {
        EngineKind.Claude => "https://privacy.claude.com/en/articles/12109829-how-do-i-change-my-model-improvement-privacy-settings",
        EngineKind.Codex => "https://help.openai.com/en/articles/7730893-data-controls-in-chatgpt",
        EngineKind.Gemini => "https://ai.google.dev/gemini-api/terms#data-use-paid",
        _ => null,
    };

    public bool IsGemini => SelectedEngine?.Kind == EngineKind.Gemini;

    /// <summary>설치·로그인 단추를 보일 엔진(구독 CLI를 실행하는 Claude·Codex).</summary>
    public bool HasCliSetup => SelectedEngine is EngineOption e && EngineSetup.HasCli(e.Kind);

    public string CliText => !HasCliSetup ? ""
        : CliPath is string path ? $"찾은 프로그램: {path}"
        : SelectedEngine!.Kind == EngineKind.Codex
            ? "이 PC에서 Codex를 찾지 못했습니다. Codex 앱을 설치했다면 앱을 한 번 실행해 로그인하거나, [설치]로 Codex CLI를 설치하세요."
            : "이 PC에서 Claude Code를 찾지 못했습니다. [설치]를 누르면 공식 설치 명령이 PowerShell 창에서 실행됩니다.";

    public bool HasGeminiKey => _secrets.Get(GeminiKeyName) is not null;

    public string DuplicateUsageWarning => "결과 미확인 쪽은 이미 보낸 뒤 응답만 받지 못한 것일 수 있습니다. 다시 보내면 사용량이 한 번 더 들 수 있습니다.";

    /// <summary>외부로 보낼 지시문(이미지와 함께 이 글만 보낸다).</summary>
    public string OutgoingInstruction => Assignment is null ? "" : OcrSchema.Instruction(Assignment.Settings.Questions, isCrop: false);

    /// <summary>지시문에 명단의 이름·학번이나 PC 경로가 들어 있으면 이유를 돌려준다.</summary>
    private string? InstructionLeak(Assignment a)
        => OutboundPolicy.Check(OcrSchema.Instruction(a.Settings.Questions, isCrop: false), _roster.Load(a.Term));

    partial void OnAssignmentChanged(Assignment? value)
    {
        Problem = null;
        OnPropertyChanged(nameof(ShowLive));
        Refresh();
        OnPropertyChanged(nameof(OutgoingInstruction));
        StartNewRunCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedPageChanged(OcrPageRow? value)
    {
        OnPropertyChanged(nameof(SelectedPreviewPath));
        OnPropertyChanged(nameof(SelectedExtraRects));
    }

    partial void OnSelectedEngineChanged(EngineOption? value)
    {
        Models.Clear();
        if (value is not null)
            foreach (var m in value.Kind == EngineKind.Codex ? CodexCliEngine.LoadModels() : EngineCatalog.Defaults(value.Kind)) Models.Add(m);
        SelectedModel = Models.FirstOrDefault();
        AccountText = null;
        AccountProblem = null;
        AccountFingerprint = null;
        NeedsDataUseConfirmation = false;
        DataUseChecked = false;
        OnPropertyChanged(nameof(DataUseHelp));
        OnPropertyChanged(nameof(DataUseLink));
        OnPropertyChanged(nameof(IsGemini));
        OnPropertyChanged(nameof(HasGeminiKey));
        OnPropertyChanged(nameof(HasCliSetup));
        LocateCli();
        InstallCliCommand.NotifyCanExecuteChanged();
        LoginCliCommand.NotifyCanExecuteChanged();
        StartNewRunCommand.NotifyCanExecuteChanged();
    }

    private void LocateCli()
    {
        CliPath = SelectedEngine is EngineOption e && EngineSetup.HasCli(e.Kind) ? _locateCli(e.Kind) : null;
        OnPropertyChanged(nameof(CliText));
    }

    partial void OnSelectedModelChanged(EngineModel? value)
    {
        Efforts.Clear();
        if (value is null) return;
        Efforts.Add(new EffortOption(null));
        foreach (var e in value.Efforts) Efforts.Add(new EffortOption(e));
        SelectedEffort = Efforts.FirstOrDefault(e => e.Value == value.DefaultEffort) ?? Efforts[0];
        StartNewRunCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedRunChanged(RunView? value) => ApplyRunStates();

    partial void OnIsBusyChanged(bool value)
    {
        StartNewRunCommand.NotifyCanExecuteChanged();
        ResumeCommand.NotifyCanExecuteChanged();
        PauseCommand.NotifyCanExecuteChanged();
        RetryCheckedCommand.NotifyCanExecuteChanged();
        PrepareRedactionsCommand.NotifyCanExecuteChanged();
        ApproveCommand.NotifyCanExecuteChanged();
        ApproveAllCommand.NotifyCanExecuteChanged();
        ToggleHoldCommand.NotifyCanExecuteChanged();
        ClearExtraRectsCommand.NotifyCanExecuteChanged();
    }

    // ---- 목록 ----

    /// <summary>쪽·제거본·실행·결과를 다시 읽는다.</summary>
    public void Refresh()
    {
        var keep = SelectedPage?.Page.Id;
        var keepRun = SelectedRun?.Run.Id;
        Pages.Clear();
        Runs.Clear();
        if (Assignment is not Assignment a)
        {
            Summary = "";
            return;
        }
        var groups = PageGrouper.Group(_assignments.Pages(a.Id), a.Settings.PagesPerSubmission);
        var links = _links.List(a.Id).ToDictionary(l => l.FirstPageId);
        var students = _roster.Load(a.Term).ToDictionary(e => e.StudentId);
        var redactions = _ocr.Redactions(a.Id).ToDictionary(r => r.PageId);
        var results = _ocr.LatestResults(a.Id);
        var latest = _ocr.LatestStates(a.Id);
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            links.TryGetValue(group.Key, out var link);
            var (label, tone) = SubmissionState(link, students);
            for (var i = 0; i < group.Pages.Count; i++)
            {
                var page = group.Pages[i];
                redactions.TryGetValue(page.Id, out var red);
                Pages.Add(new OcrPageRow
                {
                    Page = page,
                    SubmissionIndex = g + 1,
                    PageInSubmission = i + 1,
                    SubmissionLabel = label,
                    SubmissionTone = tone,
                    Redaction = red,
                    RedactionCurrent = RedactionService.IsCurrent(red, a, i),
                    Result = results.GetValueOrDefault(page.Id),
                    LatestState = latest.TryGetValue(page.Id, out var st) ? st : null,
                });
            }
        }
        foreach (var run in _ocr.Runs(a.Id))
        {
            var rp = _ocr.RunPages(run.Id);
            Runs.Add(new RunView(run, rp.Count(p => p.State == OcrPageState.Done), rp.Count(p => p.State != OcrPageState.Moved),
                rp.Count(p => p.State == OcrPageState.Unknown), rp.Count(p => p.State == OcrPageState.Failed)));
        }
        SelectedRun = Runs.FirstOrDefault(r => r.Run.Id == keepRun) ?? Runs.FirstOrDefault();
        SelectedPage = Pages.FirstOrDefault(p => p.Page.Id == keep) ?? Pages.FirstOrDefault();
        ApplyRunStates();
        UpdateSummary();
    }

    private static (string, string) SubmissionState(SubmissionLink? link, IReadOnlyDictionary<Guid, RosterEntry> students)
    {
        if (link is null) return ("학생 연결 전", "neutral");
        var who = link.StudentId is Guid id && students.TryGetValue(id, out var s) ? $"{s.StudentNumber} {s.Name}" : null;
        return link.Status switch
        {
            LinkStatus.Confirmed => (who ?? "확정", "ok"),
            LinkStatus.Auto => ((who ?? "") + " (자동)", "info"),
            LinkStatus.Unresolved => ("분류안됨", "danger"),
            _ => ("학생 확인 필요", "warn"),
        };
    }

    private void ApplyRunStates()
    {
        var states = SelectedRun is null ? [] : _ocr.RunPages(SelectedRun.Run.Id).ToDictionary(p => p.PageId);
        foreach (var row in Pages)
        {
            states.TryGetValue(row.Page.Id, out var s);
            row.RunState = s?.State;
            row.RunError = s?.Error;
        }
        RebuildRetryRows();
        RetryCheckedCommand.NotifyCanExecuteChanged();
        ResumeCommand.NotifyCanExecuteChanged();
    }

    private void UpdateSummary()
    {
        var total = Pages.Count;
        var approved = Pages.Count(p => p.CanSend);
        var done = Pages.Count(p => p.Result is not null);
        var held = Pages.Count(p => p.Redaction?.Held == true);
        Summary = $"쪽 {total} · 제거본 승인 {approved} · 보류 {held} · OCR 완료 {done} · 남은 쪽 {Pages.Count(p => p.Result is null && p.Redaction?.Held != true)}";
    }

    // ---- 제거본 ----

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private async Task PrepareRedactions()
    {
        if (Assignment is not Assignment a) return;
        IsBusy = true;
        Problem = null;
        var paths = AssignmentFolders.For(_workRoot, a);
        var rows = Pages.ToList();
        var failed = 0;
        try
        {
            await Task.Run(() =>
            {
                foreach (var row in rows)
                {
                    try
                    {
                        _redactions.Prepare(a, paths, row.Page, row.PageInSubmission - 1);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException)
                    {
                        failed++;
                    }
                }
            });
        }
        finally
        {
            IsBusy = false;
        }
        StatusMessage = failed == 0 ? "개인정보 제거본을 만들었습니다. 쪽마다 확인한 뒤 승인하세요." : $"제거본 {failed}쪽을 만들지 못했습니다. 스캔 파일을 확인하세요.";
        Refresh();
    }

    private bool NotBusy() => !IsBusy;

    /// <summary>미리보기에서 끈 사각형을 지울 영역으로 더한다. 제거본을 다시 만들고 승인을 푼다.</summary>
    public void AddExtraRect(NormalizedRect rect)
    {
        if (IsBusy)
        {
            Problem = "OCR 실행 중에는 제거본을 고칠 수 없습니다. 일시정지한 뒤 고치세요.";
            return;
        }
        if (Assignment is not Assignment a || SelectedPage is not OcrPageRow row) return;
        var extras = (row.Redaction?.ExtraRects ?? []).Append(rect).ToList();
        _redactions.Prepare(a, AssignmentFolders.For(_workRoot, a), row.Page, row.PageInSubmission - 1, extras);
        StatusMessage = "지울 영역을 더했습니다. 다시 확인한 뒤 승인하세요.";
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void ClearExtraRects()
    {
        if (Assignment is not Assignment a || SelectedPage is not OcrPageRow row || row.Redaction is null) return;
        _redactions.Prepare(a, AssignmentFolders.For(_workRoot, a), row.Page, row.PageInSubmission - 1, []);
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void Approve(OcrPageRow? row)
    {
        row ??= SelectedPage;
        if (row?.Redaction is null || !row.RedactionCurrent) return;
        _redactions.SetApproved(row.Redaction, true);
        var next = Pages.SkipWhile(p => p != row).Skip(1).FirstOrDefault(p => p.Redaction is { Approved: false } && p.RedactionCurrent);
        Refresh();
        if (next is not null) SelectedPage = Pages.FirstOrDefault(p => p.Page.Id == next.Page.Id);
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void ApproveAll()
    {
        var n = 0;
        foreach (var row in Pages.Where(p => p.Redaction is { Approved: false } && p.RedactionCurrent))
        {
            _redactions.SetApproved(row.Redaction!, true);
            n++;
        }
        StatusMessage = $"제거본 {n}쪽을 승인했습니다.";
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(NotBusy))]
    private void ToggleHold(OcrPageRow? row)
    {
        row ??= SelectedPage;
        if (row?.Redaction is null) return;
        _redactions.SetHeld(row.Redaction, !row.Redaction.Held);
        Refresh();
    }

    [RelayCommand]
    private void SaveRedactedPdf()
    {
        if (Assignment is not Assignment a) return;
        var sendable = Pages.Where(p => p.CanSend).ToList();
        if (sendable.Count == 0)
        {
            Problem = "승인한 제거본이 없습니다.";
            return;
        }
        var path = _dialogs.PickSavePath($"{AssignmentFolders.SafeName(a.Name)}_개인정보제거본.pdf", "PDF (*.pdf)|*.pdf");
        if (path is null) return;
        try
        {
            // 외부 OCR로 보낼 때와 같이 승인한 내용(해시)을 확인한 바이트만 쓴다. 확인한 바이트를 작업 폴더에 옮겨 두고
            // 그것으로 PDF를 만들어, 확인 뒤 원래 파일이 바뀌어도 PDF에 들어가지 않게 한다.
            using var scratch = new ScratchFolder();
            var images = new List<string>();
            foreach (var row in sendable)
            {
                var (png, problem) = RedactionService.ReadForSending(row.Redaction, a, row.PageInSubmission - 1);
                if (png is null)
                {
                    Problem = $"{row.Title}: {problem}";
                    return;
                }
                var copy = Path.Combine(scratch.Path, $"{images.Count:D4}.png");
                File.WriteAllBytes(copy, png);
                images.Add(copy);
            }
            RedactedPdfWriter.Write(images, path);
            StatusMessage = $"제거본 {images.Count}쪽으로 PDF를 만들었습니다.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Problem = "PDF를 저장하지 못했습니다: " + ex.Message;
        }
    }

    // ---- 엔진 계정·데이터 사용 확인 ----

    [RelayCommand]
    private void SaveGeminiKey()
    {
        _secrets.Set(GeminiKeyName, GeminiKeyInput);
        GeminiKeyInput = null;
        OnPropertyChanged(nameof(HasGeminiKey));
        StatusMessage = HasGeminiKey ? "Gemini API 키를 이 PC 사용자만 열 수 있게 저장했습니다." : "Gemini API 키를 지웠습니다.";
        _ = CheckAccount();
    }

    [RelayCommand]
    private async Task CheckAccount()
    {
        if (SelectedEngine is not EngineOption e) return;
        AccountText = "확인 중…";
        AccountProblem = null;
        LocateCli();
        var check = await _engines(e.Kind).CheckAccountAsync(CancellationToken.None);
        AccountText = check.Description;
        AccountProblem = check.Problem;
        AccountFingerprint = check.Fingerprint;
        NeedsDataUseConfirmation = check.Ready && !_gate.IsConfirmed(e.Kind, check.Fingerprint!);
        StartNewRunCommand.NotifyCanExecuteChanged();
    }

    /// <summary>그 회사의 공식 설치 명령을 눈에 보이는 PowerShell 창에서 실행한다(앱은 설치 파일을 내려받지 않는다).</summary>
    [RelayCommand(CanExecute = nameof(HasCliSetup))]
    private void InstallCli()
    {
        if (SelectedEngine is not EngineOption e || !EngineSetup.HasCli(e.Kind)) return;
        Launch(EngineSetup.Install(e.Kind), "설치 창을 열었습니다. 창에서 설치가 끝나면 [로그인]을 누르세요.");
    }

    /// <summary>
    /// 찾은 CLI의 자체 로그인 명령을 PowerShell 창에서 실행한다. 로그인 화면은 그 회사의 것이고 앱은 로그인 정보를 보지 않는다.
    /// 설치 창에서 방금 설치했을 수 있으므로 누를 때 다시 찾는다(단추는 늘 켜 둔다).
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasCliSetup))]
    private void LoginCli()
    {
        if (SelectedEngine is not EngineOption e) return;
        LocateCli();
        if (CliPath is not string exe)
        {
            Problem = "로그인할 프로그램을 찾지 못했습니다. [설치]를 눌러 설치를 마친 뒤 다시 누르세요.";
            return;
        }
        Launch(EngineSetup.Login(e.Kind, exe), "로그인 창을 열었습니다. 브라우저에서 로그인을 마친 뒤 [계정 확인]을 누르세요.");
    }

    private void Launch(TerminalCommand command, string opened)
    {
        Problem = null;
        if (_terminal.Launch(command) is string error) Problem = error;
        else StatusMessage = opened;
    }

    [RelayCommand]
    private void ConfirmDataUse()
    {
        if (SelectedEngine is not EngineOption e || AccountFingerprint is null || !DataUseChecked) return;
        _gate.Confirm(e.Kind, AccountFingerprint);
        NeedsDataUseConfirmation = false;
        StatusMessage = "이 계정의 모델 학습 미사용 확인을 기록했습니다(앱을 끄면 다시 묻습니다).";
        StartNewRunCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void OpenDataUseLink()
    {
        if (DataUseLink is string url) _dialogs.OpenLink(url);
    }

    // ---- 실행 ----

    private bool CanStart() => !IsBusy && Assignment is not null && SelectedEngine is not null && SelectedModel is not null;

    /// <summary>체크한 쪽(없으면 OCR 결과가 없는 승인 쪽 전부)으로 새 실행을 시작한다.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartNewRun()
    {
        if (Assignment is not Assignment a || SelectedEngine is null || SelectedModel is null) return;
        Problem = null;
        if (InstructionLeak(a) is string leak)
        {
            Problem = leak;
            return;
        }
        var chosen = Pages.Where(p => p.IsChecked).ToList();
        // 결과가 있는 쪽은 다시 보내지 않는다. 결과 미확인 쪽은 체크하고 사용량 확인을 해야 넣는다.
        var candidates = (chosen.Count > 0 ? chosen : Pages.Where(p => !p.IsUnknown).ToList()).Where(p => p.Result is null).ToList();
        if (candidates.Any(p => p.IsUnknown) && !AcknowledgeDuplicateUsage)
        {
            Problem = DuplicateUsageWarning + " 아래 확인란을 체크한 뒤 다시 누르세요.";
            return;
        }
        var targets = candidates.Where(p => p.CanSend).ToList();
        var skipped = candidates.Count - targets.Count;
        if (targets.Count == 0)
        {
            Problem = "보낼 쪽이 없습니다. OCR 결과가 없고 개인정보 제거본을 승인한 쪽만 보냅니다.";
            return;
        }
        AcknowledgeDuplicateUsage = false;
        var settings = new OcrRunSettings(SelectedEngine.Kind, SelectedModel.Id, SelectedEffort?.Value);
        var run = _ocr.CreateRun(a.Id, settings, targets.Select(p => p.Page.Id).ToList());
        if (skipped > 0) StatusMessage = $"제거본을 승인하지 않았거나 보류한 {skipped}쪽은 넣지 않았습니다.";
        // 새 실행의 엔진·모델은 매번 교사가 다시 고른다.
        SelectedEngine = null;
        foreach (var p in Pages) p.IsChecked = false;
        Refresh();
        SelectedRun = Runs.FirstOrDefault(r => r.Run.Id == run.Id);
        await RunAsync(run.Id);
    }

    private bool CanResume() => !IsBusy && SelectedRun is { Run.Status: not OcrRunStatus.Completed };

    [RelayCommand(CanExecute = nameof(CanResume))]
    private Task Resume() => SelectedRun is null ? Task.CompletedTask : RunAsync(SelectedRun.Run.Id);

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Pause() => _runCancel?.Cancel();

    private bool CanRetry() => !IsBusy && SelectedRun is not null;

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private async Task RetryChecked()
    {
        if (SelectedRun is null) return;
        var ids = RetryRows.Where(p => p.RetryChecked).Select(p => p.Page.Id).ToList();
        if (ids.Count == 0)
        {
            Problem = "다시 보낼 결과 미확인·실패 쪽을 체크하세요.";
            return;
        }
        if (RetryRows.Any(p => p.RetryChecked && p.RunState == OcrPageState.Unknown) && !AcknowledgeDuplicateUsage)
        {
            Problem = DuplicateUsageWarning + " 확인란을 체크한 뒤 다시 누르세요.";
            return;
        }
        _ocr.ResetForRetry(SelectedRun.Run.Id, ids);
        AcknowledgeDuplicateUsage = false;
        foreach (var p in Pages) p.RetryChecked = false;
        // 다시 보낼 쪽은 이제 보낼 차례다(실시간 진행이 앞 상태를 잘못 세지 않게).
        ApplyRunStates();
        await RunAsync(SelectedRun.Run.Id);
    }

    [RelayCommand]
    private void CheckRemaining()
    {
        foreach (var p in Pages) p.IsChecked = p.Result is null && p.CanSend && p.RunState is not (OcrPageState.Pending or OcrPageState.Waiting);
    }

    /// <summary>다시 보내기 목록의 쪽을 모두 고른다.</summary>
    [RelayCommand]
    private void CheckUnknown()
    {
        foreach (var p in RetryRows) p.RetryChecked = true;
    }

    [RelayCommand]
    private void ClearRetryChecks()
    {
        foreach (var p in RetryRows) p.RetryChecked = false;
    }

    /// <summary>고른 실행에서 결과 미확인·실패인 쪽을 다시 보내기 목록에 모은다(체크는 그대로 둔다).</summary>
    private void RebuildRetryRows()
    {
        var rows = Pages.Where(p => p.RunState is OcrPageState.Unknown or OcrPageState.Failed).ToList();
        if (rows.SequenceEqual(RetryRows)) return;
        foreach (var gone in RetryRows.Except(rows).ToList())
        {
            gone.RetryChecked = false;
            RetryRows.Remove(gone);
        }
        for (var i = 0; i < rows.Count; i++)
        {
            if (i < RetryRows.Count && ReferenceEquals(RetryRows[i], rows[i])) continue;
            RetryRows.Remove(rows[i]);
            RetryRows.Insert(i, rows[i]);
        }
    }

    /// <summary>실행을 시작할 때 실시간 진행을 그 실행 기준으로 맞춘다.</summary>
    private void StartLive(Assignment a, Guid runId)
    {
        LiveLog.Clear();
        _liveAssignmentId = a.Id;
        _liveLabels = Pages.ToDictionary(p => p.Page.Id, p => (p.Title, p.SubmissionLabel));
        var pages = _ocr.RunPages(runId);
        _liveStates = pages.ToDictionary(p => p.PageId, p => p.State);
        CountLive(pages);
        LiveCurrent = null;
        OnPropertyChanged(nameof(ShowLive));
    }

    /// <summary>저장한 상태로 진행 수를 센다(시작할 때와 끝난 뒤 맞춘다).</summary>
    private void CountLive(IReadOnlyList<OcrRunPage> pages)
    {
        LiveTotal = pages.Count(p => p.State != OcrPageState.Moved);
        LiveDone = pages.Count(p => p.State == OcrPageState.Done);
        LiveFailed = pages.Count(p => p.State == OcrPageState.Failed);
        LiveUnknown = pages.Count(p => p.State == OcrPageState.Unknown);
    }

    /// <summary>쪽 하나의 진행을 실시간 진행 수와 내역에 반영한다(이 실행 안 앞 상태를 빼고 새 상태를 센다).</summary>
    private void ApplyLive(OcrProgress p)
    {
        var (title, student) = _liveLabels.TryGetValue(p.PageId, out var label) ? label : ("쪽", "");
        if (p.State == OcrPageState.Sending)
        {
            LiveCurrent = $"{title} · {student} 보내는 중…";
            return;
        }
        OcrPageState? before = _liveStates.TryGetValue(p.PageId, out var was) ? was : null;
        _liveStates[p.PageId] = p.State;
        if (before == OcrPageState.Failed) LiveFailed--;
        if (before == OcrPageState.Unknown) LiveUnknown--;
        if (before == OcrPageState.Done) LiveDone--;
        switch (p.State)
        {
            case OcrPageState.Done:
                LiveDone++;
                LiveLog.Insert(0, new LiveEntry(DateTime.Now, title, student, "완료", "ok", null));
                break;
            case OcrPageState.Failed:
                LiveFailed++;
                LiveLog.Insert(0, new LiveEntry(DateTime.Now, title, student, "실패", "danger", p.Message));
                break;
            case OcrPageState.Unknown:
                LiveUnknown++;
                LiveLog.Insert(0, new LiveEntry(DateTime.Now, title, student, "결과 미확인", "danger", p.Message));
                break;
            case OcrPageState.Moved:
                if (before != OcrPageState.Moved) LiveTotal--;
                break;
            case OcrPageState.Waiting:
                LiveLog.Insert(0, new LiveEntry(DateTime.Now, title, student, "잠시 대기", "info", p.Message));
                break;
        }
        if (LiveFailed < 0) LiveFailed = 0;
        if (LiveUnknown < 0) LiveUnknown = 0;
        LiveCurrent = null;
    }

    private async Task RunAsync(Guid runId)
    {
        if (Assignment is not Assignment a) return;
        IsBusy = true;
        Problem = null;
        _runCancel = new CancellationTokenSource();
        var done = 0;
        StartLive(a, runId);
        var progress = new Progress<OcrProgress>(p =>
        {
            if (p.State == OcrPageState.Done) done++;
            StatusMessage = $"{a.Name} OCR 진행 중… 이번 실행에서 완료 {done}쪽";
            // 실시간 진행은 보고 있는 화면과 상관없이 이 실행 기준으로 센다.
            ApplyLive(p);
            // 쪽 목록은 이 과제를 보고 있을 때만, 지금 목록에서 그 쪽을 찾아 바꾼다(다시 만들어졌어도).
            if (Assignment?.Id != a.Id) return;
            var row = Pages.FirstOrDefault(r => r.Page.Id == p.PageId);
            if (row is null) return;
            if (SelectedRun?.Run.Id == p.RunId)
            {
                row.RunState = p.State;
                row.RunError = p.Message;
            }
            if (p.Result is not null) row.Result = p.Result;
            UpdateSummary();
            RebuildRetryRows();
        });
        RunEnd end;
        try
        {
            StatusMessage = "엔진 계정을 확인하는 중…";
            end = await Task.Run(() => _runner.RunAsync(runId, a, progress, _runCancel.Token));
        }
        catch (Exception ex)
        {
            end = new RunEnd(OcrRunStatus.Paused, "실행 중 오류: " + ex.Message);
            try
            {
                _ocr.ResolveSending(runId, "실행 중 오류로 응답을 확인하지 못했습니다: " + ex.Message);
                _ocr.SetRunStatus(runId, OcrRunStatus.Paused, end.Reason);
            }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
            }
        }
        finally
        {
            _runCancel.Dispose();
            _runCancel = null;
            IsBusy = false;
        }
        // 실행이 끝나면 저장한 상태로 진행 수를 맞춘다(놓친 보고가 있어도 맞게).
        try
        {
            CountLive(_ocr.RunPages(runId));
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
        }
        LiveCurrent = null;
        if (end.Status == OcrRunStatus.Paused)
        {
            Problem = end.Reason;
            if (end.Reason == OcrRunner.NeedsDataUseConfirmation)
            {
                var run = _ocr.GetRun(runId);
                if (run is not null)
                {
                    SelectedEngine = EngineOptions.First(o => o.Kind == run.Settings.Engine);
                    await CheckAccount();
                }
            }
        }
        else StatusMessage = $"{a.Name} OCR 실행이 끝났습니다.";
        RunFinished?.Invoke(a);
        if (Assignment?.Id == a.Id) Refresh();
    }
}
