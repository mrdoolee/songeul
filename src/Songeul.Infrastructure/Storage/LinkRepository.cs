using Microsoft.Data.Sqlite;
using Songeul.Core.Matching;
using static Songeul.Infrastructure.Storage.SqlHelpers;

namespace Songeul.Infrastructure.Storage;

/// <summary>그사이 명단에서 지운 학생으로 연결하려 했다(아무것도 저장하지 않았다).</summary>
public sealed class StudentNotOnRosterException()
    : InvalidOperationException("명단에서 지운 학생이 있어 저장하지 않았습니다. 목록을 다시 확인한 뒤 고르세요.");

/// <summary>제출 건(첫 쪽)과 학생의 연결 저장소.</summary>
public sealed class LinkRepository(Database db)
{
    private const string OnRosterSql = """
        SELECT EXISTS (SELECT 1 FROM roster_entries r JOIN assignments a ON a.school_year = r.school_year AND a.semester = r.semester
                       WHERE a.id = $a AND r.student_id = $s)
        """;

    /// <summary>그 과제 학기 명단에 있는 학생인지(쓰는 트랜잭션 안에서 확인한다).</summary>
    private static bool OnRoster(SqliteConnection c, SqliteTransaction tx, Guid assignmentId, Guid studentId)
    {
        using var cmd = Command(c, tx, OnRosterSql, ("$a", assignmentId.ToString()), ("$s", studentId.ToString()));
        return (long)cmd.ExecuteScalar()! != 0;
    }

    private static void EnsureOnRoster(SqliteConnection c, SqliteTransaction tx, Guid assignmentId, Guid? studentId)
    {
        if (studentId is Guid s && !OnRoster(c, tx, assignmentId, s)) throw new StudentNotOnRosterException();
    }

    private const string InsertSql = """
        INSERT INTO submission_links (assignment_id, first_page_id, student_id, auto_student_id, status, reading_json, note, auto_applied, updated_at)
        VALUES ($a, $p, $s, $auto, $status, $json, $note, $applied, $now)
        ON CONFLICT (assignment_id, first_page_id) DO UPDATE SET
            student_id = excluded.student_id, auto_student_id = excluded.auto_student_id, status = excluded.status,
            reading_json = excluded.reading_json, note = excluded.note, auto_applied = excluded.auto_applied, updated_at = excluded.updated_at
        """;

    /// <summary>그대로 저장한다(교사 결정도 덮어쓴다).</summary>
    public void Upsert(SubmissionLink link)
    {
        using var c = db.Open();
        Run(c, null, InsertSql, Args(link));
    }

    /// <summary>
    /// 인식 결과를 저장한다. 그사이 교사가 확정·분류안됨으로 정한 행은 덮어쓰지 않는다.
    /// 저장했으면 true.
    /// </summary>
    public bool UpsertRecognition(SubmissionLink link)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        // 읽는 사이 명단에서 지운 학생은 연결하지 않고 확인 필요로 남긴다.
        var student = link.StudentId is Guid s && !OnRoster(c, tx, link.AssignmentId, s) ? null : link.StudentId;
        var auto = link.AutoStudentId is Guid au && !OnRoster(c, tx, link.AssignmentId, au) ? null : link.AutoStudentId;
        if (student != link.StudentId || auto != link.AutoStudentId)
            link = link with
            {
                StudentId = student,
                AutoStudentId = auto,
                Status = student is null && link.Status == LinkStatus.Auto ? LinkStatus.NeedsReview : link.Status,
                AutoApplied = student is not null && link.AutoApplied,
                Note = "읽은 학생이 명단에서 지워졌습니다. 학생을 다시 고르세요.",
            };
        var written = Run(c, tx, InsertSql + "\nWHERE submission_links.status NOT IN ('Confirmed', 'Unresolved')", Args(link)) > 0;
        tx.Commit();
        return written;
    }

    public IReadOnlyList<SubmissionLink> List(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, """
            SELECT first_page_id, student_id, auto_student_id, status, reading_json, note, auto_applied
            FROM submission_links WHERE assignment_id = $a
            """, ("$a", assignmentId.ToString()));
        using var r = cmd.ExecuteReader();
        var list = new List<SubmissionLink>();
        while (r.Read())
        {
            list.Add(new SubmissionLink(assignmentId, Guid.Parse(r.GetString(0)),
                r.IsDBNull(1) ? null : Guid.Parse(r.GetString(1)),
                r.IsDBNull(2) ? null : Guid.Parse(r.GetString(2)),
                Enum.Parse<LinkStatus>(r.GetString(3)), r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5),
                r.GetInt32(6) != 0));
        }
        return list;
    }

    /// <summary>교사가 학생을 확정한다. null이면 분류안됨(Unresolved). 자동 제안과 자동 연결 여부는 남긴다.</summary>
    public void Confirm(Guid assignmentId, Guid firstPageId, Guid? studentId)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        EnsureOnRoster(c, tx, assignmentId, studentId);
        Run(c, tx, """
            INSERT INTO submission_links (assignment_id, first_page_id, student_id, auto_student_id, status, reading_json, note, auto_applied, updated_at)
            VALUES ($a, $p, $s, NULL, $status, 'null', NULL, 0, $now)
            ON CONFLICT (assignment_id, first_page_id) DO UPDATE SET
                student_id = excluded.student_id, status = excluded.status, updated_at = excluded.updated_at
            """,
            ("$a", assignmentId.ToString()), ("$p", firstPageId.ToString()), ("$s", studentId?.ToString()),
            ("$status", (studentId is null ? LinkStatus.Unresolved : LinkStatus.Confirmed).ToString()), ("$now", Now()));
        tx.Commit();
    }

    /// <summary>
    /// 정정 목록을 한 번에 적용한다: 연결(학생 또는 분류안됨)과 현재 제출본 지정을 한 트랜잭션으로 저장한다.
    /// </summary>
    public void ApplyBatch(Guid assignmentId, IReadOnlyList<(Guid FirstPageId, Guid? StudentId)> links, IReadOnlyList<(Guid StudentId, Guid FirstPageId)> designations)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        // 정정 목록을 만든 뒤 명단에서 지운 학생이 있으면 아무것도 쓰지 않는다.
        foreach (var (_, student) in links) EnsureOnRoster(c, tx, assignmentId, student);
        foreach (var (student, _) in designations) EnsureOnRoster(c, tx, assignmentId, student);
        var now = Now();
        foreach (var (page, student) in links)
            Run(c, tx, """
                INSERT INTO submission_links (assignment_id, first_page_id, student_id, auto_student_id, status, reading_json, note, auto_applied, updated_at)
                VALUES ($a, $p, $s, NULL, $status, 'null', NULL, 0, $now)
                ON CONFLICT (assignment_id, first_page_id) DO UPDATE SET
                    student_id = excluded.student_id, status = excluded.status, updated_at = excluded.updated_at
                """,
                ("$a", assignmentId.ToString()), ("$p", page.ToString()), ("$s", student?.ToString()),
                ("$status", (student is null ? LinkStatus.Unresolved : LinkStatus.Confirmed).ToString()), ("$now", now));
        foreach (var (student, page) in designations)
            Run(c, tx, """
                INSERT INTO current_designations (assignment_id, student_id, first_page_id) VALUES ($a, $s, $p)
                ON CONFLICT (assignment_id, student_id) DO UPDATE SET first_page_id = excluded.first_page_id
                """, ("$a", assignmentId.ToString()), ("$s", student.ToString()), ("$p", page.ToString()));
        tx.Commit();
    }

    /// <summary>교사가 지정한 학생별 현재 제출본(첫 쪽).</summary>
    public IReadOnlyDictionary<Guid, Guid> Designations(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, "SELECT student_id, first_page_id FROM current_designations WHERE assignment_id = $a", ("$a", assignmentId.ToString()));
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<Guid, Guid>();
        while (r.Read()) map[Guid.Parse(r.GetString(0))] = Guid.Parse(r.GetString(1));
        return map;
    }

    public void Designate(Guid assignmentId, Guid studentId, Guid firstPageId) => ApplyBatch(assignmentId, [], [(studentId, firstPageId)]);

    private static (string, object?)[] Args(SubmissionLink link) =>
    [
        ("$a", link.AssignmentId.ToString()), ("$p", link.FirstPageId.ToString()), ("$s", link.StudentId?.ToString()),
        ("$auto", link.AutoStudentId?.ToString()), ("$status", link.Status.ToString()), ("$json", link.ReadingJson),
        ("$note", link.Note), ("$applied", link.AutoApplied ? 1 : 0), ("$now", Now()),
    ];
}
