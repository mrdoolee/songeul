using Songeul.Core.Domain;

namespace Songeul.Core.Roster;

/// <summary>
/// 명단 반영 옵션. Withdraw: 명단에서 빠진 학생 중 교사가 전출로 고른 학생.
/// EnrollOn: 이미 명단이 있는 학기에 새로 들어온 학생(전입)과 재전입 학생의 적용일. 재전입이 있으면 반드시 필요하다.
/// </summary>
public sealed record RosterApplyOptions(IReadOnlySet<Guid> Withdraw, DateOnly WithdrawOn, DateOnly? EnrollOn)
{
    public static RosterApplyOptions None { get; } = new(new HashSet<Guid>(), DateOnly.MinValue, null);
}

public enum RosterEventKind { Enrolled, Withdrawn, Reenrolled }

public sealed record RosterEvent(Guid StudentId, Term Term, RosterEventKind Kind, DateOnly EffectiveOn);

/// <summary>미리보기 이후 다른 곳에서 명단이 바뀌어 반영을 거부했다.</summary>
public sealed class RosterConflictException(string message) : Exception(message);
