using Songeul.Core.Domain;

namespace Songeul.Core.Roster;

/// <summary>검증과 학급 결정을 마친 가져오기 행.</summary>
public sealed record IncomingRosterRow(ValidRosterRow Row, string ClassLabel);

public sealed record RosterChange(RosterEntry Existing, IncomingRosterRow Incoming)
{
    /// <summary>전출 처리된 학생이 다시 명단에 나타났다(재전입).</summary>
    public bool IsReenrollment => Existing.WithdrawnOn is not null;

    /// <summary>교사가 같은 학생으로 확인해 학번을 바꾼다.</summary>
    public bool IsRenumber => Existing.StudentNumber != Incoming.Row.StudentNumber;
}

/// <summary>기존 학기 명단과 새로 가져온 명단의 차이. 학번으로 짝짓는다.</summary>
public sealed record RosterDiff(
    IReadOnlyList<IncomingRosterRow> Added,
    IReadOnlyList<RosterChange> Changed,
    IReadOnlyList<RosterEntry> Missing,
    IReadOnlyList<RosterChange> Unchanged)
{
    public static RosterDiff Compute(IReadOnlyList<RosterEntry> existing, IReadOnlyList<IncomingRosterRow> incoming)
    {
        var byNumber = existing.ToDictionary(e => e.StudentNumber, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var added = new List<IncomingRosterRow>();
        var changed = new List<RosterChange>();
        var unchanged = new List<RosterChange>();

        foreach (var raw in incoming)
        {
            seen.Add(raw.Row.StudentNumber);
            if (!byNumber.TryGetValue(raw.Row.StudentNumber, out var entry))
            {
                added.Add(raw);
                continue;
            }
            var row = KeepKnownParts(entry, raw);
            if (IsSame(entry, row))
                unchanged.Add(new RosterChange(entry, row));
            else
                changed.Add(new RosterChange(entry, row));
        }

        var missing = existing.Where(e => e.WithdrawnOn is null && !seen.Contains(e.StudentNumber)).ToList();
        return new RosterDiff(added, changed, missing, unchanged);
    }

    /// <summary>빠진 학생과 새 행을 교사가 같은 학생으로 확인했다. 내부 학생 ID를 유지하고 학번을 바꾸는 변경으로 옮긴다.</summary>
    public RosterDiff Renumber(RosterEntry missing, IncomingRosterRow added)
    {
        if (!Missing.Contains(missing)) throw new ArgumentException("명단에서 빠진 학생이 아닙니다.", nameof(missing));
        if (!Added.Contains(added)) throw new ArgumentException("새로 추가된 행이 아닙니다.", nameof(added));
        var row = KeepKnownParts(missing, added);
        return this with
        {
            Added = Added.Where(a => a != added).ToList(),
            Missing = Missing.Where(m => m != missing).ToList(),
            Changed = [.. Changed, new RosterChange(missing, row)],
        };
    }

    /// <summary>
    /// 학번형 명단처럼 학년·반·번호가 모두 빈 행이면, 학급이 그대로일 때 기존 학년·반·번호를 유지한다.
    /// 학급이 바뀌었으면 예전 값은 맞지 않으므로 비운다.
    /// </summary>
    private static IncomingRosterRow KeepKnownParts(RosterEntry entry, IncomingRosterRow incoming)
    {
        var r = incoming.Row;
        if (r.Grade is not null || r.ClassNo is not null || r.Number is not null) return incoming;
        if (entry.ClassLabel != incoming.ClassLabel) return incoming;
        return incoming with { Row = r with { Grade = entry.Grade, ClassNo = entry.ClassNo, Number = entry.Number } };
    }

    private static bool IsSame(RosterEntry e, IncomingRosterRow r)
        => e.WithdrawnOn is null
           && e.StudentNumber == r.Row.StudentNumber
           && e.Name == r.Row.Name
           && e.ClassLabel == r.ClassLabel
           && e.Grade == r.Row.Grade
           && e.ClassNo == r.Row.ClassNo
           && e.Number == r.Row.Number;
}
