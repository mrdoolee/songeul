using Songeul.Core.Assignments;
using Songeul.Core.Ocr;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Ocr;

/// <summary>시간과 대기(테스트에서 바꿔 끼운다).</summary>
public interface IClock
{
    DateTime Now { get; }
    Task Delay(TimeSpan delay, CancellationToken cancellation);
}

public sealed class SystemClock : IClock
{
    public DateTime Now => DateTime.Now;
    public Task Delay(TimeSpan delay, CancellationToken cancellation) => Task.Delay(delay, cancellation);
}

/// <summary>
/// 모델 학습·제품 개선 미사용 확인. 앱 실행 동안 (엔진, 계정 지문)마다 한 번 교사 확인을 받는다.
/// 계정·API 키가 바뀌면 지문이 달라져 다시 묻는다.
/// </summary>
public sealed class DataUseGate
{
    private readonly HashSet<(EngineKind, string)> _confirmed = [];
    private readonly Lock _lock = new();

    public bool IsConfirmed(EngineKind kind, string fingerprint)
    {
        lock (_lock) return _confirmed.Contains((kind, fingerprint));
    }

    public void Confirm(EngineKind kind, string fingerprint)
    {
        lock (_lock) _confirmed.Add((kind, fingerprint));
    }
}

/// <summary>쪽 하나의 진행. 완료면 Result에 저장한 결과를 담아 화면이 DB를 다시 읽지 않게 한다.</summary>
public sealed record OcrProgress(Guid RunId, Guid PageId, OcrPageState State, string? Message, PageOcrResult? Result = null);

/// <summary>실행이 끝난 이유. Paused면 Reason에 멈춘 이유.</summary>
public sealed record RunEnd(OcrRunStatus Status, string? Reason);

/// <summary>
/// 실행 안 쪽들을 순서대로 보낸다. 쪽마다 보내기 직전에 계정·데이터 사용 확인과 제거본(승인·보류·현재 영역·승인한 내용)을
/// 다시 확인하고, Sending을 저장한 뒤 호출한다. 성공 결과와 완료를 함께 저장한다.
/// 완료·결과 미확인·실패 쪽은 건너뛴다. 속도 제한은 RetryPolicy대로 기다리고, 한도·인증·네트워크·교사 일시정지는 멈춘다.
/// </summary>
public sealed class OcrRunner(OcrRepository repo, AssignmentRepository assignments, RosterRepository roster, Func<EngineKind, IOcrEngine> engines, DataUseGate gate, IClock? clock = null)
{
    public const string TeacherPaused = "교사가 일시정지했습니다.";
    public const string NeedsDataUseConfirmation = "이 엔진 계정의 모델 학습·제품 개선 미사용 설정을 확인해야 보낼 수 있습니다.";
    public const string RepeatedNoResponse = "응답 없는 요청이 이어져 멈췄습니다. 연결 상태를 확인한 뒤 재개하세요.";

    private readonly IClock _clock = clock ?? new SystemClock();

    /// <summary>보내기 전 계정 확인. 준비되지 않았으면 멈춘 이유를 돌려준다.</summary>
    public async Task<(AccountCheck Account, string? Blocker)> PreflightAsync(EngineKind kind, CancellationToken cancellation)
    {
        var account = await engines(kind).CheckAccountAsync(cancellation).ConfigureAwait(false);
        if (!account.Ready) return (account, account.Problem ?? "엔진 계정을 확인하지 못했습니다.");
        if (!gate.IsConfirmed(kind, account.Fingerprint!)) return (account, NeedsDataUseConfirmation);
        return (account, null);
    }

    /// <summary>쪽 → 제출 건 안 쪽 번호(0부터). 지금 묶음 기준.</summary>
    private Dictionary<Guid, int> PageIndexes(Assignment a)
    {
        var map = new Dictionary<Guid, int>();
        foreach (var g in PageGrouper.Group(assignments.Pages(a.Id), a.Settings.PagesPerSubmission))
            for (var i = 0; i < g.Pages.Count; i++) map[g.Pages[i].Id] = i;
        return map;
    }

    public async Task<RunEnd> RunAsync(Guid runId, Assignment assignment, IProgress<OcrProgress>? progress, CancellationToken cancellation)
    {
        var run = repo.GetRun(runId) ?? throw new InvalidOperationException("실행을 찾을 수 없습니다.");
        var engine = engines(run.Settings.Engine);

        RunEnd Pause(string reason)
        {
            repo.SetRunStatus(runId, OcrRunStatus.Paused, reason);
            return new RunEnd(OcrRunStatus.Paused, reason);
        }

        void Report(Guid page, OcrPageState state, string? message) => progress?.Report(new OcrProgress(runId, page, state, message));

        repo.SetRunStatus(runId, OcrRunStatus.Running, null);
        var noResponseStreak = 0;

        while (true)
        {
            if (cancellation.IsCancellationRequested) return Pause(TeacherPaused);
            var pages = repo.RunPages(runId);
            var now = _clock.Now;
            var next = pages.FirstOrDefault(p => p.State == OcrPageState.Pending)
                       ?? pages.Where(p => p.State == OcrPageState.Waiting).OrderBy(p => p.NextAttemptAt).FirstOrDefault();
            if (next is null)
            {
                repo.SetRunStatus(runId, OcrRunStatus.Completed, null);
                return new RunEnd(OcrRunStatus.Completed, null);
            }
            if (next.State == OcrPageState.Waiting && next.NextAttemptAt is DateTime at && at > now)
            {
                try
                {
                    await _clock.Delay(at - now, cancellation).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return Pause(TeacherPaused);
                }
                continue;
            }

            // 쪽마다 보내기 직전에 계정과 데이터 사용 확인을 다시 본다(그사이 계정·키가 바뀌었을 수 있다).
            string fingerprint;
            try
            {
                var (account, blocker) = await PreflightAsync(run.Settings.Engine, cancellation).ConfigureAwait(false);
                if (blocker is not null) return Pause(blocker);
                fingerprint = account.Fingerprint!;
            }
            catch (OperationCanceledException)
            {
                return Pause(TeacherPaused);
            }

            // 과제 설정·묶음·제거본을 저장소에서 다시 읽어 지금 상태로 확인한다.
            var current = assignments.Get(assignment.Id) ?? assignment;
            if (OutboundPolicy.Check(OcrSchema.Instruction(current.Settings.Questions, false), roster.Load(current.Term)) is string leak)
                return Pause(leak);
            var redaction = repo.Redactions(current.Id).FirstOrDefault(r => r.PageId == next.PageId);
            var (png, problem) = PageIndexes(current).TryGetValue(next.PageId, out var index)
                ? RedactionService.ReadForSending(redaction, current, index)
                : (null, "과제에서 이 쪽을 찾을 수 없습니다.");
            if (png is null)
            {
                repo.MarkFailed(runId, next.PageId, problem!);
                Report(next.PageId, OcrPageState.Failed, problem);
                continue;
            }

            repo.MarkSending(runId, next.PageId);
            Report(next.PageId, OcrPageState.Sending, null);
            OcrOutcome outcome;
            try
            {
                outcome = await engine.RecognizeAsync(
                    new OcrRequest(png, redaction!.Code, current.Settings.Questions, run.Settings, false, fingerprint, index), cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                repo.MarkUnknown(runId, next.PageId, "일시정지할 때 응답을 기다리고 있었습니다. 사용량이 이미 들었을 수 있습니다.");
                Report(next.PageId, OcrPageState.Unknown, null);
                return Pause(TeacherPaused);
            }
            catch (Exception ex)
            {
                // 보냈는지 알 수 없는 오류: 결과 미확인으로 두고 멈춘다.
                repo.MarkUnknown(runId, next.PageId, "엔진 호출 중 오류: " + ex.Message);
                Report(next.PageId, OcrPageState.Unknown, ex.Message);
                return Pause("엔진 호출 중 오류로 멈췄습니다: " + ex.Message);
            }

            if (outcome.Succeeded)
            {
                noResponseStreak = 0;
                var usage = outcome.Usage ?? new OcrUsage(null, null, null);
                var result = QuestionScope.JoinRepeats(outcome.Result!, current.Settings.Questions);
                var saved = repo.SaveSuccess(runId, next.PageId, result, usage);
                progress?.Report(saved
                    ? new OcrProgress(runId, next.PageId, OcrPageState.Done, null, new PageOcrResult(next.PageId, runId, run.Settings, result, usage, _clock.Now))
                    : new OcrProgress(runId, next.PageId, OcrPageState.Moved, null));
                continue;
            }

            var decision = RetryPolicy.Decide(outcome.Failure!, next.Retries);
            switch (decision.Action)
            {
                case RetryAction.Retry:
                    repo.MarkWaiting(runId, next.PageId, next.Retries + 1, _clock.Now + decision.Delay, decision.Reason);
                    Report(next.PageId, OcrPageState.Waiting, decision.Reason);
                    break;
                case RetryAction.Pause:
                    repo.MarkPending(runId, next.PageId, decision.Reason);
                    Report(next.PageId, OcrPageState.Pending, decision.Reason);
                    return Pause(decision.Reason);
                case RetryAction.FailPage:
                    noResponseStreak = 0;
                    repo.MarkFailed(runId, next.PageId, decision.Reason);
                    Report(next.PageId, OcrPageState.Failed, decision.Reason);
                    break;
                case RetryAction.MarkUnknown:
                    repo.MarkUnknown(runId, next.PageId, decision.Reason);
                    Report(next.PageId, OcrPageState.Unknown, decision.Reason);
                    if (++noResponseStreak >= 2) return Pause(RepeatedNoResponse);
                    break;
            }
        }
    }

    /// <summary>
    /// 박스 재인식: 실행 설정 그대로 제거본의 지정 영역만 읽는다. 결과는 저장하지 않는다(교사가 확인 뒤 적용).
    /// 보내기 전에 계정·데이터 사용 확인과 제거본(승인·보류·현재 영역·승인한 내용)을 확인한다.
    /// </summary>
    public async Task<OcrOutcome> RecognizeBoxAsync(OcrRun run, Assignment assignment, Guid pageId, NormalizedRect rect, CancellationToken cancellation)
    {
        var (account, blocker) = await PreflightAsync(run.Settings.Engine, cancellation).ConfigureAwait(false);
        if (blocker is not null) return OcrOutcome.Fail(OcrFailureKind.Auth, blocker);
        var current = assignments.Get(assignment.Id) ?? assignment;
        var red = repo.Redactions(current.Id).FirstOrDefault(r => r.PageId == pageId);
        var found = PageIndexes(current).TryGetValue(pageId, out var index);
        if (OutboundPolicy.Check(OcrSchema.Instruction(current.Settings.Questions, true, found ? index : null), roster.Load(current.Term)) is string leak)
            return OcrOutcome.Fail(OcrFailureKind.Other, leak);
        var (png, problem) = found
            ? RedactionService.ReadForSending(red, current, index)
            : (null, "과제에서 이 쪽을 찾을 수 없습니다.");
        if (png is null) return OcrOutcome.Fail(OcrFailureKind.Other, problem!);
        using var scratch = new ScratchFolder();
        var copy = Path.Combine(scratch.Path, "page.png");
        await File.WriteAllBytesAsync(copy, png, cancellation).ConfigureAwait(false);
        var crop = Redactor.CropPng(copy, rect);
        return await engines(run.Settings.Engine).RecognizeAsync(
            new OcrRequest(crop, red!.Code, current.Settings.Questions, run.Settings, true, account.Fingerprint, index), cancellation).ConfigureAwait(false);
    }
}
