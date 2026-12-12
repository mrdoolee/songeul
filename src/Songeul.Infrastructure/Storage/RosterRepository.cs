using System.Globalization;
using Microsoft.Data.Sqlite;
using Songeul.Core.Domain;
using Songeul.Core.Roster;

namespace Songeul.Infrastructure.Storage;

public sealed class RosterRepository(Database db)
{
    private const string DateFormat = "yyyy-MM-dd";
    private const string EntryColumns = "student_id, student_number, name, grade, class_no, number, class_label, enrolled_on, withdrawn_on";

    public IReadOnlyList<Term> ListTerms()
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT school_year, semester FROM terms ORDER BY school_year DESC, semester DESC";
        using var r = cmd.ExecuteReader();
        var terms = new List<Term>();
        while (r.Read()) terms.Add(new Term(r.GetInt32(0), r.GetInt32(1)));
        return terms;
    }

    public void AddTerm(Term term)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO terms (school_year, semester) VALUES ($y, $s)";
        cmd.Parameters.AddWithValue("$y", term.SchoolYear);
        cmd.Parameters.AddWithValue("$s", term.Semester);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<RosterEntry> Load(Term term)
    {
        using var c = db.Open();
        return Query(c, null, term, $"SELECT {EntryColumns} FROM roster_entries WHERE school_year = $y AND semester = $s ORDER BY class_label, number, student_number");
    }

    public IReadOnlyList<RosterEvent> LoadEvents(Term term, Guid studentId)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT kind, effective_on FROM roster_events WHERE student_id = $id AND school_year = $y AND semester = $s ORDER BY id";
        cmd.Parameters.AddWithValue("$id", studentId.ToString());
        cmd.Parameters.AddWithValue("$y", term.SchoolYear);
        cmd.Parameters.AddWithValue("$s", term.Semester);
        using var r = cmd.ExecuteReader();
        var list = new List<RosterEvent>();
        while (r.Read())
            list.Add(new RosterEvent(studentId, term, Enum.Parse<RosterEventKind>(r.GetString(0)), ParseDate(r.GetString(1))));
        return list;
    }

    /// <summary>학기의 모든 전입·전출 이력을 학생별로 묶는다(적용일 순).</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyList<RosterEvent>> LoadAllEvents(Term term)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT student_id, kind, effective_on FROM roster_events WHERE school_year = $y AND semester = $s ORDER BY effective_on, id";
        cmd.Parameters.AddWithValue("$y", term.SchoolYear);
        cmd.Parameters.AddWithValue("$s", term.Semester);
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<Guid, List<RosterEvent>>();
        while (r.Read())
        {
            var id = Guid.Parse(r.GetString(0));
            if (!map.TryGetValue(id, out var list)) map[id] = list = [];
            list.Add(new RosterEvent(id, term, Enum.Parse<RosterEventKind>(r.GetString(1)), ParseDate(r.GetString(2))));
        }
        return map.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<RosterEvent>)kv.Value);
    }

    /// <summary>
    /// 차이를 한 트랜잭션으로 적용한다. 미리보기 이후 명단이 바뀌었으면 <see cref="RosterConflictException"/>.
    /// 빠진 학생은 교사가 고른 경우에만 전출일을 기록한다.
    /// </summary>
    public void Apply(Term term, RosterDiff diff, RosterApplyOptions options)
    {
        if (diff.Changed.Any(ch => ch.IsReenrollment) && options.EnrollOn is null)
            throw new ArgumentException("재전입 학생이 있으면 전입일이 필요합니다.", nameof(options));

        using var c = db.Open();
        using var tx = c.BeginTransaction();
        EnsureUnchanged(c, tx, term, diff);

        var now = DateTime.Now.ToString("O", CultureInfo.InvariantCulture);

        foreach (var added in diff.Added)
        {
            var id = Guid.NewGuid();
            Run(c, tx, "INSERT INTO students (id) VALUES ($id)", ("$id", id.ToString()));
            Run(c, tx, """
                INSERT INTO roster_entries (student_id, school_year, semester, student_number, name, grade, class_no, number, class_label, enrolled_on)
                VALUES ($id, $y, $s, $sn, $name, $g, $c, $n, $label, $enrolled)
                """,
                ("$id", id.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester),
                ("$sn", added.Row.StudentNumber), ("$name", added.Row.Name),
                ("$g", added.Row.Grade), ("$c", added.Row.ClassNo), ("$n", added.Row.Number), ("$label", added.ClassLabel),
                ("$enrolled", FormatDate(options.EnrollOn)));
            if (options.EnrollOn is DateOnly enrolled)
                AddEvent(c, tx, term, id, RosterEventKind.Enrolled, enrolled, now);
        }

        // 학번 변경끼리 서로 자리를 바꿔도 UNIQUE 제약에 걸리지 않도록 임시 학번으로 먼저 옮긴다.
        foreach (var change in diff.Changed.Where(ch => ch.IsRenumber))
            Run(c, tx, "UPDATE roster_entries SET student_number = $tmp WHERE student_id = $id AND school_year = $y AND semester = $s",
                ("$tmp", "~" + change.Existing.StudentId.ToString("N")), ("$id", change.Existing.StudentId.ToString()),
                ("$y", term.SchoolYear), ("$s", term.Semester));

        foreach (var change in diff.Changed)
        {
            var reenroll = change.IsReenrollment;
            Run(c, tx, $"""
                UPDATE roster_entries SET student_number = $sn, name = $name, grade = $g, class_no = $c, number = $n, class_label = $label
                {(reenroll ? ", withdrawn_on = NULL, enrolled_on = $enrolled" : "")}
                WHERE student_id = $id AND school_year = $y AND semester = $s
                """,
                ("$id", change.Existing.StudentId.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester),
                ("$sn", change.Incoming.Row.StudentNumber), ("$name", change.Incoming.Row.Name),
                ("$g", change.Incoming.Row.Grade), ("$c", change.Incoming.Row.ClassNo),
                ("$n", change.Incoming.Row.Number), ("$label", change.Incoming.ClassLabel),
                ("$enrolled", FormatDate(options.EnrollOn)));
            if (reenroll)
                AddEvent(c, tx, term, change.Existing.StudentId, RosterEventKind.Reenrolled, options.EnrollOn!.Value, now);
        }

        foreach (var missing in diff.Missing.Where(m => options.Withdraw.Contains(m.StudentId)))
        {
            Run(c, tx, "UPDATE roster_entries SET withdrawn_on = $d WHERE student_id = $id AND school_year = $y AND semester = $s",
                ("$d", FormatDate(options.WithdrawOn)),
                ("$id", missing.StudentId.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester));
            AddEvent(c, tx, term, missing.StudentId, RosterEventKind.Withdrawn, options.WithdrawOn, now);
        }

        tx.Commit();
    }

    /// <summary>
    /// 명단 한 학생의 학번·이름·학년·반·번호·학급을 고친다(학생 ID는 그대로라 연결·결과는 유지된다).
    /// 불러온 뒤 그 학생 정보가 바뀌었거나 새 학번을 다른 학생이 쓰면 <see cref="RosterConflictException"/>.
    /// </summary>
    public void UpdateEntry(RosterEntry before, RosterEntry after)
    {
        if (before.StudentId != after.StudentId || before.Term != after.Term)
            throw new ArgumentException("같은 학생·학기만 고칠 수 있습니다.", nameof(after));
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        EnsureSame(c, tx, before);
        var taken = Query(c, tx, before.Term, $"SELECT {EntryColumns} FROM roster_entries WHERE school_year = $y AND semester = $s")
            .FirstOrDefault(e => e.StudentId != before.StudentId && e.StudentNumber == after.StudentNumber);
        if (taken is not null)
            throw new RosterConflictException($"학번 {after.StudentNumber}은(는) 이미 {taken.Name} 학생이 씁니다.");
        Run(c, tx, """
            UPDATE roster_entries SET student_number = $sn, name = $name, grade = $g, class_no = $c, number = $n, class_label = $label
            WHERE student_id = $id AND school_year = $y AND semester = $s
            """,
            ("$id", before.StudentId.ToString()), ("$y", before.Term.SchoolYear), ("$s", before.Term.Semester),
            ("$sn", after.StudentNumber), ("$name", after.Name), ("$g", after.Grade), ("$c", after.ClassNo),
            ("$n", after.Number), ("$label", after.ClassLabel));
        tx.Commit();
    }

    /// <summary>
    /// 지울 수 없는 이유: 이 학기 제출 건에 연결됐거나(자동 연결 포함) 학생 조회 코드·현재 지정이 있으면 지우지 않는다
    /// (그때는 전출로 처리한다). 지울 수 있으면 null.
    /// </summary>
    public string? DeleteBlocker(RosterEntry entry)
    {
        using var c = db.Open();
        return DeleteBlocker(c, null, entry);
    }

    /// <summary>이 학기 과제 중 이 학생을 대상 학생으로 둔 과제 수(지우면 대상에서 함께 빠진다).</summary>
    public int TargetCount(RosterEntry entry)
    {
        using var c = db.Open();
        return (int)Count(c, null, """
            SELECT COUNT(*) FROM assignment_targets t JOIN assignments a ON a.id = t.assignment_id
            WHERE t.student_id = $id AND a.school_year = $y AND a.semester = $s
            """, entry);
    }

    /// <summary>
    /// 잘못 들어간 학생을 이 학기 명단에서 지운다. 이 학기 과제의 대상 학생에서도 빠진다.
    /// 연결·조회 코드가 있으면 <see cref="InvalidOperationException"/>, 불러온 뒤 바뀌었으면 <see cref="RosterConflictException"/>.
    /// </summary>
    public void DeleteEntry(RosterEntry entry)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        EnsureSame(c, tx, entry);
        if (DeleteBlocker(c, tx, entry) is string reason) throw new InvalidOperationException(reason);
        var args = new (string, object?)[] { ("$id", entry.StudentId.ToString()), ("$y", entry.Term.SchoolYear), ("$s", entry.Term.Semester) };
        Run(c, tx, """
            DELETE FROM assignment_targets WHERE student_id = $id
            AND assignment_id IN (SELECT id FROM assignments WHERE school_year = $y AND semester = $s)
            """, args);
        Run(c, tx, "DELETE FROM lookup_codes WHERE student_id = $id AND school_year = $y AND semester = $s", args);
        Run(c, tx, "DELETE FROM roster_events WHERE student_id = $id AND school_year = $y AND semester = $s", args);
        Run(c, tx, "DELETE FROM roster_entries WHERE student_id = $id AND school_year = $y AND semester = $s", args);
        // 다른 학기에도 없으면 학생 자체를 지운다.
        Run(c, tx, """
            DELETE FROM students WHERE id = $id
            AND NOT EXISTS (SELECT 1 FROM roster_entries WHERE student_id = $id)
            AND NOT EXISTS (SELECT 1 FROM roster_events WHERE student_id = $id)
            """, args);
        tx.Commit();
    }

    private static string? DeleteBlocker(SqliteConnection c, SqliteTransaction? tx, RosterEntry entry)
    {
        var links = Count(c, tx, """
            SELECT COUNT(*) FROM submission_links l JOIN assignments a ON a.id = l.assignment_id
            WHERE (l.student_id = $id OR l.auto_student_id = $id) AND a.school_year = $y AND a.semester = $s
            """, entry);
        if (links > 0) return $"{entry.Name} 학생은 제출 건 {links}개에 연결돼 있어 지울 수 없습니다. 학생 연결에서 먼저 풀거나, 학교를 떠났으면 새 명단을 가져와 전출로 처리하세요.";
        var designated = Count(c, tx, """
            SELECT COUNT(*) FROM current_designations d JOIN assignments a ON a.id = d.assignment_id
            WHERE d.student_id = $id AND a.school_year = $y AND a.semester = $s
            """, entry);
        if (designated > 0) return $"{entry.Name} 학생은 과제의 현재 제출본으로 지정돼 있어 지울 수 없습니다.";
        // 현황 전송 때 미리 만든 공개 ID 자리만 있으면 막지 않는다(코드를 발급했거나 발급 중일 때만 막는다).
        var codes = Count(c, tx, """
            SELECT COUNT(*) FROM lookup_codes WHERE student_id = $id AND school_year = $y AND semester = $s
            AND (code_hash IS NOT NULL OR code_protected IS NOT NULL OR pending_protected IS NOT NULL OR issued_at IS NOT NULL)
            """, entry);
        if (codes > 0) return $"{entry.Name} 학생은 학생 조회 코드가 있어 지울 수 없습니다.";
        return null;
    }

    private static long Count(SqliteConnection c, SqliteTransaction? tx, string sql, RosterEntry entry)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", entry.StudentId.ToString());
        cmd.Parameters.AddWithValue("$y", entry.Term.SchoolYear);
        cmd.Parameters.AddWithValue("$s", entry.Term.Semester);
        return (long)cmd.ExecuteScalar()!;
    }

    /// <summary>불러온 학생 정보가 지금도 같은지 확인한다.</summary>
    private static void EnsureSame(SqliteConnection c, SqliteTransaction tx, RosterEntry expected)
    {
        var now = Query(c, tx, expected.Term, $"SELECT {EntryColumns} FROM roster_entries WHERE school_year = $y AND semester = $s")
            .FirstOrDefault(e => e.StudentId == expected.StudentId);
        if (now != expected)
            throw new RosterConflictException($"그사이 {expected.StudentNumber} {expected.Name} 학생 정보가 바뀌었습니다. 명단을 다시 확인하세요.");
    }

    /// <summary>차이를 계산할 때 본 명단과 지금 명단이 같은지 확인한다.</summary>
    private static void EnsureUnchanged(SqliteConnection c, SqliteTransaction tx, Term term, RosterDiff diff)
    {
        var current = Query(c, tx, term, $"SELECT {EntryColumns} FROM roster_entries WHERE school_year = $y AND semester = $s")
            .ToDictionary(e => e.StudentId);

        var seen = diff.Changed.Select(ch => ch.Existing)
            .Concat(diff.Unchanged.Select(u => u.Existing))
            .Concat(diff.Missing);
        foreach (var expected in seen)
        {
            if (!current.TryGetValue(expected.StudentId, out var now) || now != expected)
                throw new RosterConflictException($"미리보기 이후 {expected.StudentNumber} {expected.Name} 학생 정보가 바뀌었습니다. 명단을 다시 가져오세요.");
        }

        var numbers = current.Values.Select(e => e.StudentNumber).ToHashSet(StringComparer.Ordinal);
        var renumbered = diff.Changed.Where(ch => ch.IsRenumber).Select(ch => ch.Existing.StudentNumber).ToHashSet(StringComparer.Ordinal);
        foreach (var added in diff.Added.Select(a => a.Row.StudentNumber)
                     .Concat(diff.Changed.Where(ch => ch.IsRenumber).Select(ch => ch.Incoming.Row.StudentNumber)))
        {
            if (numbers.Contains(added) && !renumbered.Contains(added))
                throw new RosterConflictException($"미리보기 이후 학번 {added}가 이미 명단에 들어왔습니다. 명단을 다시 가져오세요.");
        }
    }

    private static List<RosterEntry> Query(SqliteConnection c, SqliteTransaction? tx, Term term, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$y", term.SchoolYear);
        cmd.Parameters.AddWithValue("$s", term.Semester);
        using var r = cmd.ExecuteReader();
        var list = new List<RosterEntry>();
        while (r.Read())
        {
            list.Add(new RosterEntry(
                Guid.Parse(r.GetString(0)), term, r.GetString(1), r.GetString(2),
                r.IsDBNull(3) ? null : r.GetInt32(3),
                r.IsDBNull(4) ? null : r.GetInt32(4),
                r.IsDBNull(5) ? null : r.GetInt32(5),
                r.GetString(6),
                r.IsDBNull(7) ? null : ParseDate(r.GetString(7)),
                r.IsDBNull(8) ? null : ParseDate(r.GetString(8))));
        }
        return list;
    }

    private static void AddEvent(SqliteConnection c, SqliteTransaction tx, Term term, Guid id, RosterEventKind kind, DateOnly on, string now)
        => Run(c, tx, """
            INSERT INTO roster_events (student_id, school_year, semester, kind, effective_on, recorded_at)
            VALUES ($id, $y, $s, $kind, $on, $now)
            """,
            ("$id", id.ToString()), ("$y", term.SchoolYear), ("$s", term.Semester),
            ("$kind", kind.ToString()), ("$on", FormatDate(on)), ("$now", now));

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, DateFormat, CultureInfo.InvariantCulture);

    private static string? FormatDate(DateOnly? date) => date?.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static void Run(SqliteConnection c, SqliteTransaction tx, string sql, params (string Name, object? Value)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}
