using Songeul.Core.Matching;

namespace Songeul.Core.Submissions;

/// <summary>
/// 제출 건 하나의 판정 재료. Sequence는 가져온 순서(첫 쪽), AllPagesOcrDone은 모든 쪽의 OCR 결과가 있음,
/// HasOcrProblem은 어느 쪽이 실패·결과 미확인으로 남음, ManualCurrent는 교사가 이 건을 그 학생의 현재 제출본으로 지정함.
/// </summary>
public sealed record SubmissionFacts(
    Guid FirstPageId,
    int Sequence,
    Guid? StudentId,
    LinkStatus? Status,
    bool AllPagesOcrDone,
    bool HasOcrProblem,
    bool ManualCurrent = false,
    string? GroupProblem = null)
{
    /// <summary>학생이 정해졌는지: 교사 확정 또는 자동 연결.</summary>
    public bool Linked => StudentId is not null && Status is LinkStatus.Confirmed or LinkStatus.Auto;
}

/// <summary>Pending: 처리전, Done: 처리됨, Unsorted: 분류안됨.</summary>
public enum ArchiveFolder { Pending, Done, Unsorted }

/// <summary>Current: 그 학생의 현재 제출본. Previous: 이전 제출본(이력). WaitingReplacement: 교체본이지만 아직 연결·OCR이 끝나지 않음.</summary>
public enum SubmissionRole { None, Current, Previous, WaitingReplacement }

public sealed record SubmissionVerdict(Guid FirstPageId, SubmissionRole Role, ArchiveFolder Folder, string? Reason);

/// <summary>
/// 학생별 현재 제출본과 제출 건별 보관 위치를 정한다.
/// 한 학생에게 여러 건이 연결되면 교사 지정이 우선이고, 지정이 없으면 가장 나중에 가져온 건이
/// 연결과 모든 쪽 OCR을 마쳤을 때 현재가 된다(그 전에는 이전 건을 계속 쓴다).
/// </summary>
public static class CurrentSubmission
{
    public const string NoStudent = "학생 연결을 확인해야 합니다.";
    public const string UnresolvedReason = "학생을 정하지 못했습니다.";
    public const string OcrProblem = "OCR이 실패했거나 결과를 확인하지 못한 쪽이 있습니다.";

    public static IReadOnlyList<SubmissionVerdict> Resolve(IReadOnlyList<SubmissionFacts> facts)
    {
        var roles = new Dictionary<Guid, SubmissionRole>();
        foreach (var group in facts.Where(f => f.Linked).GroupBy(f => f.StudentId!.Value))
        {
            var list = group.OrderBy(f => f.Sequence).ToList();
            bool Ready(SubmissionFacts f) => f.AllPagesOcrDone && !f.HasOcrProblem && f.GroupProblem is null;
            SubmissionFacts current;
            var manual = list.Where(f => f.ManualCurrent).ToList();
            if (manual.Count > 0) current = manual[^1];
            else
            {
                var ready = list.Where(Ready).ToList();
                // 준비된 건이 없으면 가장 먼저 낸 건을 계속 쓴다(교체본은 준비될 때까지 기다림).
                current = Ready(list[^1]) ? list[^1] : ready.Count > 0 ? ready[^1] : list[0];
            }
            foreach (var f in list)
                roles[f.FirstPageId] = f == current ? SubmissionRole.Current
                    : f.Sequence > current.Sequence && manual.Count == 0 ? SubmissionRole.WaitingReplacement
                    : SubmissionRole.Previous;
        }

        return facts.Select(f =>
        {
            var role = roles.GetValueOrDefault(f.FirstPageId, SubmissionRole.None);
            if (f.Status is null) return new SubmissionVerdict(f.FirstPageId, role, ArchiveFolder.Pending, null);
            if (f.Status == LinkStatus.Unresolved) return new SubmissionVerdict(f.FirstPageId, role, ArchiveFolder.Unsorted, UnresolvedReason);
            if (!f.Linked) return new SubmissionVerdict(f.FirstPageId, role, ArchiveFolder.Unsorted, NoStudent);
            if (f.GroupProblem is not null) return new SubmissionVerdict(f.FirstPageId, role, ArchiveFolder.Unsorted, f.GroupProblem);
            if (f.HasOcrProblem) return new SubmissionVerdict(f.FirstPageId, role, ArchiveFolder.Unsorted, OcrProblem);
            if (!f.AllPagesOcrDone) return new SubmissionVerdict(f.FirstPageId, role, ArchiveFolder.Pending, null);
            return new SubmissionVerdict(f.FirstPageId, role, ArchiveFolder.Done, null);
        }).ToList();
    }
}
