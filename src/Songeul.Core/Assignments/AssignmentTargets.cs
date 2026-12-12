using Songeul.Core.Domain;
using Songeul.Core.Roster;

namespace Songeul.Core.Assignments;

/// <summary>배정일 기준 과제 대상 학생: 선택 학급에서 배정일에 재학 중인 학생.</summary>
public static class AssignmentTargets
{
    public static IReadOnlyList<RosterEntry> Select(IReadOnlyList<RosterEntry> roster, IReadOnlyCollection<string> classLabels, DateOnly assignedOn)
        => Select(roster, classLabels, assignedOn, new Dictionary<Guid, IReadOnlyList<RosterEvent>>());

    /// <summary>
    /// 전입·전출 이력이 있는 학생은 이력으로 배정일 재학 여부를 정한다(지난 날짜로 만든 과제에도 맞게).
    /// 이력이 없으면 명단의 전입일·전출일을 쓴다: 전입일 ≤ 배정일, 전출일 &gt; 배정일.
    /// </summary>
    public static IReadOnlyList<RosterEntry> Select(
        IReadOnlyList<RosterEntry> roster,
        IReadOnlyCollection<string> classLabels,
        DateOnly assignedOn,
        IReadOnlyDictionary<Guid, IReadOnlyList<RosterEvent>> history)
    {
        var classes = classLabels.ToHashSet(StringComparer.Ordinal);
        return roster
            .Where(e => classes.Contains(e.ClassLabel))
            .Where(e => history.TryGetValue(e.StudentId, out var events) && events.Count > 0
                ? EnrolledByHistory(events, assignedOn)
                : (e.EnrolledOn is null || e.EnrolledOn <= assignedOn) && (e.WithdrawnOn is null || e.WithdrawnOn > assignedOn))
            .OrderBy(e => e.ClassLabel, StringComparer.Ordinal)
            .ThenBy(e => e.Number)
            .ThenBy(e => e.StudentNumber, StringComparer.Ordinal)
            .ToList();
    }

    private static bool EnrolledByHistory(IReadOnlyList<RosterEvent> events, DateOnly day)
    {
        var ordered = events.OrderBy(e => e.EffectiveOn).ToList();
        // 첫 이력이 전출이면 그 전에는 재학 중, 전입·재전입이면 그 전에는 재학 전.
        var enrolled = ordered[0].Kind == RosterEventKind.Withdrawn;
        foreach (var ev in ordered.Where(e => e.EffectiveOn <= day))
            enrolled = ev.Kind != RosterEventKind.Withdrawn;
        return enrolled;
    }
}
