using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Songeul.App.Services;
using Songeul.Core.Ocr;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Recognition;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;

namespace Songeul.App.ViewModels;

/// <summary>왼쪽 단계 메뉴 한 칸.</summary>
public sealed record StepItem(int Number, string Title, string Subtitle, string Group)
{
    public string Crumb => $"{Number}단계";

    /// <summary>이전·다음 버튼에 쓰는 이름(예: ‘3단계 스캔 가져오기’).</summary>
    public string Label => $"{Number}단계 {Title}";
}

/// <summary>
/// 화면들을 묶는다: 명단 화면에서 고른 학기를 과제 화면에, 과제 화면에서 고른 과제를 스캔 가져오기 화면에 넘기고,
/// 각 화면의 상태 메시지를 하단에 보인다.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public RosterViewModel Roster { get; }
    public AssignmentsViewModel Assignments { get; }
    public ScanImportViewModel ScanImport { get; }
    public LinkingViewModel Linking { get; }
    public OcrViewModel Ocr { get; }
    public ReviewViewModel Review { get; }
    public AccumulateViewModel Accumulate { get; }
    public StudentLookupViewModel Lookup { get; }

    public IReadOnlyList<StepItem> Steps { get; } =
    [
        new(RosterStep, "학기 · 명단", "학기 고르고 명단 가져오기", "준비"),
        new(AssignmentStep, "과제 만들기", "이름 · 쪽수 · 대상 학생", "준비"),
        new(ScanStep, "스캔 가져오기", "JPG · PDF 묶음 확인", "과제 처리"),
        new(RegionStep, "영역 · 문항", "가져온 스캔에 영역 그리기", "과제 처리"),
        new(LinkingStep, "학생 연결", "누구 학습지인지 확정", "과제 처리"),
        new(OcrStep, "답안 OCR", "개인정보 제거 · 외부 OCR", "과제 처리"),
        new(ReviewStep, "검토 · 정리", "원본과 대조 · 파일 정리", "과제 처리"),
        new(AccumulateStep, "누적 · 출력", "학생별 누적 · XLSX · HWPX", "결과 활용"),
        new(LookupStep, "학생 조회", "개인 링크 · 제출 현황", "결과 활용"),
    ];

    public const int RosterStep = 1, AssignmentStep = 2, ScanStep = 3, RegionStep = 4, LinkingStep = 5,
        OcrStep = 6, ReviewStep = 7, AccumulateStep = 8, LookupStep = 9;

    [ObservableProperty] private string? _statusMessage;

    /// <summary>왼쪽 단계 메뉴를 번호만 보이게 접었다.</summary>
    [ObservableProperty] private bool _isSidebarCollapsed;

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    /// <summary>알림이 사라지면 화면들의 알림 글을 비운다(같은 알림이 다시 나도 또 뜨게).</summary>
    public void ClearStatusMessages()
    {
        Roster.StatusMessage = null;
        Assignments.StatusMessage = null;
        ScanImport.StatusMessage = null;
        Linking.StatusMessage = null;
        Ocr.StatusMessage = null;
        Review.StatusMessage = null;
        Accumulate.StatusMessage = null;
        Lookup.StatusMessage = null;
        StatusMessage = null;
    }

    /// <summary>
    /// 어느 화면에서든 오래 걸리는 작업(스캔 가져오기·식별 칸 읽기·OCR·다시 읽기·내보내기·조회 시트)이 진행 중이다.
    /// 알림 창이 작업이 끝날 때까지 떠 있게 한다.
    /// </summary>
    public bool IsWorking => ScanImport.IsBusy || Linking.RecognizeAllCommand.IsRunning || Ocr.IsBusy || Review.IsBusy
                             || Accumulate.IsBusy || Lookup.IsBusy;
    private int _selectedStepIndex;

    /// <summary>
    /// 보고 있는 화면. 과제 만들기·영역 화면을 떠나기 전에 저장하지 않은 입력을 묻고, 머물기를 고르면 바꾸지 않는다.
    /// </summary>
    public int SelectedStepIndex
    {
        get => _selectedStepIndex;
        set
        {
            if (value == _selectedStepIndex) return;
            if (!CanLeave(CurrentStep.Number))
            {
                // 메뉴·탭이 이미 새 칸을 고른 상태라 지금과 잠시 뒤에 한 번 더 알려 되돌린다.
                OnPropertyChanged();
                SynchronizationContext.Current?.Post(_ => OnPropertyChanged(nameof(SelectedStepIndex)), null);
                return;
            }
            _selectedStepIndex = value;
            OnPropertyChanged();
            OnSelectedStepIndexChanged();
        }
    }

    public StepItem CurrentStep => Steps[Math.Clamp(SelectedStepIndex, 0, Steps.Count - 1)];

    /// <summary>스캔 가져오기부터는 머리 줄에서 과제를 바로 바꿀 수 있다.</summary>
    public bool ShowsAssignmentPicker => CurrentStep.Number >= ScanStep;

    public StepItem? NextStep => SelectedStepIndex + 1 < Steps.Count ? Steps[SelectedStepIndex + 1] : null;
    public StepItem? PreviousStep => SelectedStepIndex > 0 ? Steps[SelectedStepIndex - 1] : null;

    [RelayCommand]
    private void GoNext()
    {
        if (NextStep is not null) SelectedStepIndex++;
    }

    [RelayCommand]
    private void GoPrevious()
    {
        if (PreviousStep is not null) SelectedStepIndex--;
    }

    /// <summary>학생 연결을 바꾼 뒤 아직 하지 않은 파일 정리. 연결 화면을 떠날 때·앱을 닫을 때 한 번에 한다.</summary>
    private Core.Assignments.Assignment? _pendingArchive;

    /// <summary>화면을 떠나도 되는지: 그 화면에서 저장하지 않은 입력을 저장·버리기·머물기로 처리한다(다음 화면은 저장한 설정을 쓴다).</summary>
    private bool CanLeave(int number) => number switch
    {
        RosterStep => Roster.ConfirmLeaveEdit(),
        AssignmentStep => Assignments.ConfirmLeaveBasics(),
        RegionStep => Assignments.ConfirmLeaveRegions(),
        _ => true,
    };

    /// <summary>앱을 닫기 전: 저장하지 않은 입력을 처리하고 미뤄 둔 파일 정리를 한다. 머물기를 고르면 false(닫지 않는다).</summary>
    public bool PrepareToClose()
    {
        // 고치던 학생 정보: 머물기를 고르거나 저장하지 못하면 닫지 않는다(버리기는 언제나 고를 수 있다).
        if (!Roster.ConfirmLeaveEdit()) return false;
        if (!Assignments.ConfirmLeaveDrafts())
        {
            // DB·파일 오류로 저장할 수 없으면 앱에 갇히지 않게 그래도 닫을지 묻는다.
            // 그때는 미뤄 둔 파일 정리도 하지 않는다(다음 실행 때 시작하면서 맞춘다).
            return Assignments.StorageFailed && Assignments.ConfirmCloseAnyway();
        }
        try
        {
            FlushPendingWork();
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException or UnauthorizedAccessException)
        {
            // 닫는 중 파일 정리에 실패해도 닫는다. 다음 실행 때 시작하면서 보관 위치를 다시 맞춘다.
        }
        return true;
    }

    /// <summary>미뤄 둔 파일 정리를 지금 한다.</summary>
    public void FlushPendingWork()
    {
        if (_pendingArchive is { } a)
        {
            _pendingArchive = null;
            Review.ArchiveFor(a);
        }
    }

    private void OnSelectedStepIndexChanged()
    {
        OnPropertyChanged(nameof(CurrentStep));
        OnPropertyChanged(nameof(ShowsAssignmentPicker));
        OnPropertyChanged(nameof(NextStep));
        OnPropertyChanged(nameof(PreviousStep));
        if (CurrentStep.Number != LinkingStep) FlushPendingWork();
        if (CurrentStep.Number == RegionStep) Assignments.RefreshScans();
        if (CurrentStep.Number == OcrStep) Ocr.Refresh();
        if (CurrentStep.Number == ReviewStep) Review.Refresh();
        if (CurrentStep.Number == AccumulateStep) Accumulate.Refresh();
        if (CurrentStep.Number == LookupStep)
        {
            Lookup.RefreshLayout();
            Lookup.Refresh();
        }
    }

    public MainViewModel(RosterViewModel roster, AssignmentsViewModel assignments, ScanImportViewModel scanImport, LinkingViewModel linking, OcrViewModel ocr, ReviewViewModel review, AccumulateViewModel accumulate, StudentLookupViewModel lookup)
    {
        Lookup = lookup;
        Lookup.Term = roster.SelectedTerm;
        Lookup.Assignment = assignments.Selected;
        Lookup.PropertyChanged += OnChildChanged;
        Accumulate = accumulate;
        Accumulate.Term = roster.SelectedTerm;
        Accumulate.Assignment = assignments.Selected;
        Accumulate.PropertyChanged += OnChildChanged;
        Review = review;
        Review.Assignment = assignments.Selected;
        Review.PropertyChanged += OnChildChanged;
        // OCR 실행이 끝나거나 정정을 적용하면 작업 사본을 처리전·처리됨·분류안됨으로 바로 정리한다.
        ocr.RunFinished += a => Review.ArchiveFor(a);
        // 연결을 하나 바꿀 때마다 파일을 옮기면 확정할 때마다 화면이 멈추므로, 연결 화면을 떠날 때 한 번에 정리한다.
        linking.LinksChanged += () =>
        {
            if (linking.Assignment is not { } a) return;
            if (_pendingArchive is { } other && other.Id != a.Id) Review.ArchiveFor(other);
            _pendingArchive = a;
        };
        Roster = roster;
        Assignments = assignments;
        ScanImport = scanImport;
        Linking = linking;
        Ocr = ocr;
        Ocr.Assignment = Assignments.Selected;
        Ocr.PropertyChanged += OnChildChanged;
        Assignments.Term = Roster.SelectedTerm;
        ScanImport.Assignment = Assignments.Selected;
        Linking.Assignment = Assignments.Selected;
        ScanImport.Reloaded += () =>
        {
            Linking.Refresh();
            Assignments.RefreshScans();
        };
        // 파일 정리(연결 화면을 떠날 때·OCR 완료·수동 정리)로 경로가 바뀌면 연결 화면을 새 경로로 다시 불러온다.
        Review.Archived += a =>
        {
            if (Linking.Assignment?.Id == a.Id) Linking.Refresh();
            if (Assignments.Selected?.Id == a.Id) Assignments.RefreshScans();
        };
        // 지울 과제의 미뤄 둔 파일 정리는 버리고, 그 과제로 작업 중이면 삭제를 막는다.
        Assignments.RecoverMoves = Review.RecoverMoves;
        Assignments.Deleting += a =>
        {
            if (_pendingArchive?.Id == a.Id) _pendingArchive = null;
            Lookup.QueueRemoval(a);   // 실패하면 예외로 삭제를 멈춘다(시트에 답이 남은 채 앱에서만 지워지지 않게)
        };
        Assignments.Deleted += a =>
        {
            _ = Lookup.RemoveAssignmentAsync(a);
        };
        Assignments.BusyReason = a =>
            Linking.Assignment?.Id == a.Id && Linking.RecognizeAllCommand.IsRunning ? "학생 연결에서 식별 칸을 읽는 중입니다. 멈추거나 끝난 뒤 지우세요."
            : Ocr.Assignment?.Id == a.Id && Ocr.IsBusy ? "답안 OCR이 진행 중입니다. 일시정지하거나 끝난 뒤 지우세요."
            : Review.Assignment?.Id == a.Id && Review.IsBusy ? "검토 화면에서 다시 읽는 중입니다. 끝난 뒤 지우세요."
            : ScanImport.Assignment?.Id == a.Id && ScanImport.IsBusy ? "스캔을 가져오는 중입니다. 끝난 뒤 지우세요."
            : Lookup.IsBusy ? "학생 조회 시트와 주고받는 중입니다. 끝난 뒤 지우세요."
            : Accumulate.IsBusy ? "결과를 내보내는 중입니다. 끝난 뒤 지우세요."
            : null;
        Linking.PropertyChanged += OnChildChanged;
        Roster.PropertyChanged += OnChildChanged;
        Linking.RecognizeAllCommand.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Linking.RecognizeAllCommand.IsRunning)) OnPropertyChanged(nameof(IsWorking));
        };
        // 명단을 다시 읽으면(반영·수정·삭제) 과제의 학급·대상 학생과 학생 연결 선택지를 다시 만든다(지운 학생이 남지 않게).
        Roster.EntriesReloaded += () =>
        {
            Assignments.RefreshClasses();
            if (Linking.Assignment is not null) Linking.Refresh();
        };
        Assignments.PropertyChanged += OnChildChanged;
        ScanImport.PropertyChanged += OnChildChanged;
    }

    public static MainViewModel Create(Database db, IFileDialogService dialogs, string workRoot, string? secretsDirectory = null, IPrintPreview? print = null)
    {
        var rosterRepo = new RosterRepository(db);
        var assignmentRepo = new AssignmentRepository(db);
        var linkRepo = new LinkRepository(db);
        var ocrRepo = new OcrRepository(db);
        var secrets = new SecretStore(secretsDirectory ?? SecretStore.DefaultDirectory);
        var http = Infrastructure.Lookup.GasClient.CreateHttpClient();
        var processes = new ProcessRunner();
        var engines = new Dictionary<EngineKind, IOcrEngine>
        {
            [EngineKind.Claude] = new ClaudeCliEngine(processes),
            [EngineKind.Codex] = new CodexCliEngine(processes),
            [EngineKind.Gemini] = new GeminiEngine(http, () => secrets.Get(OcrViewModel.GeminiKeyName)),
        };
        var gate = new DataUseGate();
        IOcrEngine Engine(EngineKind k) => engines[k];
        var reviewRepo = new ReviewRepository(db);
        var overview = new SubmissionOverview(assignmentRepo, linkRepo, ocrRepo, rosterRepo, reviewRepo);
        var lookupRepo = new Infrastructure.Lookup.LookupRepository(db);
        var runner = new OcrRunner(ocrRepo, assignmentRepo, rosterRepo, Engine, gate);
        // 문항 제목 읽기용 인식기는 처음 쓸 때 한 번만 불러온다(모델 파일이 없으면 제목을 읽지 않는다).
        var titleReader = new Lazy<QuestionTitleReader?>(() =>
        {
            try
            {
                return new QuestionTitleReader(new TextLineRecognizer(TextLineRecognizer.DefaultModelDirectory));
            }
            catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
            {
                return null;
            }
        });
        return new MainViewModel(
            new RosterViewModel(rosterRepo, dialogs),
            new AssignmentsViewModel(assignmentRepo, rosterRepo, dialogs, workRoot, (path, rect) => titleReader.Value?.ReadTitle(path, rect)),
            new ScanImportViewModel(assignmentRepo, new ScanImporter(assignmentRepo), dialogs, workRoot,
                id => linkRepo.List(id).Select(l => l.FirstPageId).Concat(ocrRepo.LatestResults(id).Keys).ToHashSet()),
            new LinkingViewModel(assignmentRepo, rosterRepo, linkRepo,
                () => new IdFieldReader(new TextLineRecognizer(TextLineRecognizer.DefaultModelDirectory))),
            new OcrViewModel(assignmentRepo, rosterRepo, linkRepo, ocrRepo, new RedactionService(ocrRepo),
                runner, Engine, gate, secrets, dialogs, workRoot),
            new ReviewViewModel(overview, reviewRepo, ocrRepo, runner, new FileArchiver(db), dialogs, workRoot),
            new AccumulateViewModel(assignmentRepo, rosterRepo, overview, new Infrastructure.Export.HwpxExporter(processes), dialogs),
            new StudentLookupViewModel(rosterRepo, lookupRepo,
                new Infrastructure.Lookup.StudentLookupService(lookupRepo, new Infrastructure.Lookup.GasClient(http), overview, assignmentRepo, rosterRepo),
                secrets, dialogs, print ?? new PrintPreview(), new Infrastructure.Export.HwpxExporter(processes)));
    }

    private void OnChildChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == Roster && e.PropertyName == nameof(RosterViewModel.SelectedTerm))
        {
            Assignments.Term = Roster.SelectedTerm;
            Accumulate.Term = Roster.SelectedTerm;
            Lookup.Term = Roster.SelectedTerm;
        }
        // 저장한 과제 객체로 바꾸는 사이 잠깐 비는 선택은 넘기지 않는다(다른 화면이 비었다가 다시 불러오지 않게).
        if (sender == Assignments && e.PropertyName == nameof(AssignmentsViewModel.Selected)
            && !(Assignments.IsReplacing && Assignments.Selected is null))
        {
            FlushPendingWork();
            ScanImport.Assignment = Assignments.Selected;
            Linking.Assignment = Assignments.Selected;
            Ocr.Assignment = Assignments.Selected;
            Review.Assignment = Assignments.Selected;
            Accumulate.Assignment = Assignments.Selected;
            Lookup.Assignment = Assignments.Selected;
        }
        if (e.PropertyName == "IsBusy") OnPropertyChanged(nameof(IsWorking));
        if (e.PropertyName == "StatusMessage")
            StatusMessage = sender switch
            {
                RosterViewModel r => r.StatusMessage,
                AssignmentsViewModel a => a.StatusMessage,
                ScanImportViewModel s => s.StatusMessage,
                LinkingViewModel l => l.StatusMessage,
                OcrViewModel o => o.StatusMessage,
                ReviewViewModel r => r.StatusMessage,
                AccumulateViewModel acc => acc.StatusMessage,
                StudentLookupViewModel lk => lk.StatusMessage,
                _ => StatusMessage,
            };
    }
}
