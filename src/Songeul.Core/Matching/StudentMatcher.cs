using Songeul.Core.Domain;

namespace Songeul.Core.Matching;

/// <summary>학습지 식별 칸에서 읽은 값과 과제 고정값(예: 인쇄된 학년)을 합친 결과. 읽지 못한 칸은 null.</summary>
public sealed record IdFieldReading(string? StudentNumber, int? Grade, int? ClassNo, int? Number, string? Name);

public enum MatchOutcome { AutoLinked, NeedsReview, NoCandidate }

public sealed record MatchCandidate(RosterEntry Entry, int Score, IReadOnlyList<string> Reasons);

public sealed record MatchResult(MatchOutcome Outcome, RosterEntry? Linked, IReadOnlyList<MatchCandidate> Candidates, IReadOnlyList<string> Conflicts);

/// <summary>
/// 식별 칸을 과제 대상 명단과 대조한다.
/// 자동 연결은 학번 또는 (학년·)반·번호가 한 학생을 가리키고, 이름도 그 학생과 정확히 같으며, 칸끼리 어긋남이 없을 때만 한다.
/// </summary>
public static class StudentMatcher
{
    public const int MaxCandidates = 5;
    private const int MinCandidateScore = 30;

    public static MatchResult Match(IdFieldReading reading, IReadOnlyList<RosterEntry> targets)
    {
        var sn = Clean(reading.StudentNumber);
        var name = Clean(reading.Name);
        var conflicts = new List<string>();

        RosterEntry? bySn = sn is null ? null : Single(targets.Where(e => e.StudentNumber == sn));
        RosterEntry? byClassNumber = reading.ClassNo is int c && reading.Number is int n
            ? Single(targets.Where(e => ClassOf(e) == c && e.Number == n && (reading.Grade is not int g || GradeOf(e) == g)))
            : null;

        if (bySn is not null && byClassNumber is not null && bySn != byClassNumber)
            conflicts.Add($"학번 칸({sn})과 반·번호 칸({reading.ClassNo}반 {reading.Number}번)이 서로 다른 학생을 가리킵니다.");

        // 찾은 학생을 읽힌 모든 칸과 대조한다. 확인할 수 없는 칸도 어긋남으로 본다.
        var identified = bySn ?? byClassNumber;
        if (identified is not null)
        {
            var who = $"{identified.StudentNumber} {identified.Name}";
            if (sn is not null && identified.StudentNumber != sn)
                conflicts.Add($"학번 칸({sn})이 찾은 학생({who})의 학번과 다릅니다.");
            Verify(conflicts, "학년", reading.Grade, GradeOf(identified), who);
            Verify(conflicts, "반", reading.ClassNo, ClassOf(identified), who);
            Verify(conflicts, "번호", reading.Number, identified.Number, who);
            if (name is not null && identified.Name != name)
                conflicts.Add($"이름 칸({name})이 학번·반·번호로 찾은 학생({identified.Name})과 다릅니다.");
        }

        if (identified is not null && name is not null && conflicts.Count == 0)
            return new MatchResult(MatchOutcome.AutoLinked, identified, [], []);

        var candidates = targets
            .Select(e => Score(e, sn, name, reading))
            .Where(c => c.Score >= MinCandidateScore)
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Entry.StudentNumber, StringComparer.Ordinal)
            .Take(MaxCandidates)
            .ToList();

        var outcome = candidates.Count == 0 && conflicts.Count == 0 ? MatchOutcome.NoCandidate : MatchOutcome.NeedsReview;
        return new MatchResult(outcome, null, candidates, conflicts);
    }

    private static MatchCandidate Score(RosterEntry e, string? sn, string? name, IdFieldReading reading)
    {
        var score = 0;
        var reasons = new List<string>();

        if (name is not null)
        {
            // 이름 정확 일치를 학번 일치보다 높게 둔다: 숫자 오인식은 다른 학생의 실제 학번이 되기 쉽다.
            var d = HangulDistance.Compute(name, e.Name);
            if (d == 0) { score += 120; reasons.Add("이름 일치"); }
            else if (d == 1) { score += 60; reasons.Add("이름 한 글자소 차이"); }
            else if (d == 2) { score += 30; reasons.Add("이름 두 글자소 차이"); }
        }
        if (sn is not null)
        {
            if (sn == e.StudentNumber) { score += 100; reasons.Add("학번 일치"); }
            else if (DigitDistance(sn, e.StudentNumber) == 1) { score += 40; reasons.Add("학번 한 자리 차이"); }
        }
        if (reading.ClassNo is int c && ClassOf(e) == c)
        {
            if (reading.Number is int n && e.Number == n) { score += 60; reasons.Add("반·번호 일치"); }
            else { score += 10; reasons.Add("반 일치"); }
        }

        return new MatchCandidate(e, score, reasons);
    }

    private static void Verify(List<string> conflicts, string field, int? read, int? actual, string who)
    {
        if (read is not int r) return;
        if (actual is not int a)
            conflicts.Add($"{field} 칸({r})을 찾은 학생({who})의 명단 정보로 확인할 수 없습니다.");
        else if (a != r)
            conflicts.Add($"{field} 칸({r})이 찾은 학생({who})의 {field}({a})과 다릅니다.");
    }

    /// <summary>명단의 학년. 비어 있으면 "학년-반" 형식 학급 이름에서 읽는다.</summary>
    private static int? GradeOf(RosterEntry e) => e.Grade ?? ParseLabel(e.ClassLabel)?.Grade;

    /// <summary>명단의 반. 비어 있으면 "학년-반" 형식 학급 이름에서 읽는다.</summary>
    private static int? ClassOf(RosterEntry e) => e.ClassNo ?? ParseLabel(e.ClassLabel)?.ClassNo;

    private static (int Grade, int ClassNo)? ParseLabel(string label)
    {
        var parts = label.Split('-');
        return parts.Length == 2
               && int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var g)
               && int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var c)
            ? (g, c)
            : null;
    }

    private static int DigitDistance(string a, string b)
    {
        var prev = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var curr = new int[b.Length + 1];
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            prev = curr;
        }
        return prev[b.Length];
    }

    private static RosterEntry? Single(IEnumerable<RosterEntry> matches)
    {
        using var it = matches.GetEnumerator();
        if (!it.MoveNext()) return null;
        var first = it.Current;
        return it.MoveNext() ? null : first;
    }

    private static string? Clean(string? value)
    {
        var t = value?.Trim();
        return string.IsNullOrEmpty(t) ? null : t;
    }
}
