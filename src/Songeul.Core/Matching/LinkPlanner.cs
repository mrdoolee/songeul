namespace Songeul.Core.Matching;

/// <summary>
/// Auto: 자동 연결(교사 미확인). NeedsReview: 교사 확인 필요. Confirmed: 교사 확정. Unresolved: 끝내 학생을 정하지 못함(분류안됨).
/// </summary>
public enum LinkStatus { Auto, NeedsReview, Confirmed, Unresolved }

/// <summary>
/// 제출 건(첫 쪽으로 식별)과 학생의 연결. AutoStudentId는 PC 인식이 제안한 학생,
/// AutoApplied는 그 제안이 실제로 자동 연결되었는지(중복 등으로 확인 필요로 내려간 제안은 false).
/// </summary>
public sealed record SubmissionLink(
    Guid AssignmentId,
    Guid FirstPageId,
    Guid? StudentId,
    Guid? AutoStudentId,
    LinkStatus Status,
    string ReadingJson,
    string? Note,
    bool AutoApplied = false);

public sealed record PlannedLink(Guid FirstPageId, Guid? StudentId, Guid? AutoStudentId, LinkStatus Status, string? Note, bool AutoApplied);

/// <summary>
/// 수동 확인·오연결 집계. ManualDecisions: 자동 연결 없이 교사가 정한 건(확정·분류안됨).
/// AutoChangedByTeacher: 실제로 자동 연결되었던 학생을 교사가 다른 학생으로 바꾼 건(오연결).
/// </summary>
public sealed record LinkStats(int Total, int Auto, int NeedsReview, int Confirmed, int Unresolved, int AutoChangedByTeacher, int ManualDecisions)
{
    public static LinkStats From(IReadOnlyCollection<SubmissionLink> links) => new(
        links.Count,
        links.Count(l => l.Status == LinkStatus.Auto),
        links.Count(l => l.Status == LinkStatus.NeedsReview),
        links.Count(l => l.Status == LinkStatus.Confirmed),
        links.Count(l => l.Status == LinkStatus.Unresolved),
        links.Count(l => l.Status == LinkStatus.Confirmed && l.AutoApplied && l.StudentId != l.AutoStudentId),
        links.Count(l => l.Status is LinkStatus.Confirmed or LinkStatus.Unresolved && !l.AutoApplied));
}

/// <summary>인식·대조 결과를 연결 계획으로 바꾼다. 교사가 정한 연결(확정·분류안됨)은 그대로 둔다.</summary>
public static class LinkPlanner
{
    public const string DuplicateNote = "같은 학생으로 읽힌 제출 건이 더 있습니다. 원본을 보고 확인하세요.";
    public const string ConfirmedElsewhereNote = "이 학생은 이미 다른 제출 건에 확정되어 있습니다. 원본을 보고 확인하세요.";

    /// <summary>
    /// results: 이번에 읽은 제출 건. existing: 저장된 연결. currentFirstPages: 지금 묶음의 첫 쪽 전체(생략하면 results).
    /// 이번에 읽지 않은 현재 제출 건의 확정·자동 연결도 중복 판정에 넣는다. 충돌한 기존 자동 연결은 결과에 내려간 상태로 포함한다.
    /// </summary>
    public static IReadOnlyList<PlannedLink> Plan(
        IReadOnlyList<(Guid FirstPageId, MatchResult Match)> results,
        IReadOnlyList<SubmissionLink> existing,
        IReadOnlyCollection<Guid>? currentFirstPages = null)
    {
        var current = (currentFirstPages ?? results.Select(r => r.FirstPageId).ToList()).ToHashSet();
        var byPage = existing.Where(l => current.Contains(l.FirstPageId)).ToDictionary(l => l.FirstPageId);
        var readPages = results.Select(r => r.FirstPageId).ToHashSet();

        var plan = new List<PlannedLink>(results.Count);
        foreach (var (page, match) in results)
        {
            if (byPage.TryGetValue(page, out var kept) && kept.Status is LinkStatus.Confirmed or LinkStatus.Unresolved)
            {
                plan.Add(new PlannedLink(page, kept.StudentId, kept.AutoStudentId, kept.Status, kept.Note, kept.AutoApplied));
                continue;
            }
            plan.Add(match.Outcome == MatchOutcome.AutoLinked && match.Linked is not null
                ? new PlannedLink(page, match.Linked.StudentId, match.Linked.StudentId, LinkStatus.Auto, null, true)
                : new PlannedLink(page, null, null, LinkStatus.NeedsReview,
                    match.Conflicts.Count > 0 ? string.Join(" ", match.Conflicts)
                    : match.Outcome == MatchOutcome.NoCandidate ? "명단에서 맞는 학생을 찾지 못했습니다." : "읽은 값으로 학생을 하나로 정할 수 없습니다.",
                    false));
        }

        // 이번에 읽지 않은 현재 제출 건(교사가 정한 건, 멈춘 실행에서 남은 자동 연결)
        var untouched = byPage.Values.Where(l => !readPages.Contains(l.FirstPageId)).ToList();
        var confirmedStudents = plan.Where(p => p.Status == LinkStatus.Confirmed).Select(p => p.StudentId)
            .Concat(untouched.Where(l => l.Status == LinkStatus.Confirmed).Select(l => l.StudentId))
            .OfType<Guid>().ToHashSet();
        var untouchedAuto = untouched.Where(l => l.Status == LinkStatus.Auto && l.StudentId is not null)
            .Select(l => new PlannedLink(l.FirstPageId, l.StudentId, l.AutoStudentId, l.Status, l.Note, l.AutoApplied)).ToList();
        var duplicateStudents = plan.Concat(untouchedAuto).Where(p => p.Status == LinkStatus.Auto)
            .GroupBy(p => p.StudentId).Where(g => g.Count() > 1).Select(g => g.Key!.Value).ToHashSet();

        PlannedLink Demote(PlannedLink p)
        {
            if (p.Status != LinkStatus.Auto || p.StudentId is not Guid student) return p;
            if (confirmedStudents.Contains(student)) return p with { StudentId = null, Status = LinkStatus.NeedsReview, Note = ConfirmedElsewhereNote, AutoApplied = false };
            if (duplicateStudents.Contains(student)) return p with { StudentId = null, Status = LinkStatus.NeedsReview, Note = DuplicateNote, AutoApplied = false };
            return p;
        }

        var result = plan.Select(Demote).ToList();
        result.AddRange(untouchedAuto.Select(Demote).Where(p => p.Status != LinkStatus.Auto));
        return result;
    }
}
