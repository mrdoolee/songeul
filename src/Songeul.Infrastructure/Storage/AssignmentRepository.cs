using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Scans;
using static Songeul.Infrastructure.Storage.SqlHelpers;

namespace Songeul.Infrastructure.Storage;

public sealed partial class AssignmentRepository(Database db)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public void Create(Assignment a, IReadOnlyList<Guid> targetStudentIds)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        Run(c, tx, """
            INSERT INTO assignments (id, school_year, semester, name, assigned_on, settings_json, created_at, folder_name)
            VALUES ($id, $y, $s, $name, $on, $settings, $now, $folder)
            """,
            ("$id", a.Id.ToString()), ("$y", a.Term.SchoolYear), ("$s", a.Term.Semester), ("$name", a.Name),
            ("$on", FormatDate(a.AssignedOn)), ("$settings", JsonSerializer.Serialize(a.Settings, Json)), ("$now", Now()), ("$folder", a.FolderName));
        WriteClasses(c, tx, a);
        WriteTargets(c, tx, a.Id, targetStudentIds);
        tx.Commit();
    }

    /// <summary>이름·배정일·학급·설정을 바꾼다. 대상 학생과 작업 폴더 이름은 그대로 둔다.</summary>
    public void Update(Assignment a) => Update(a, null);

    /// <summary>
    /// 이름·배정일·학급·설정과 대상 학생을 한 트랜잭션으로 바꾼다(중간에 실패하면 아무것도 바꾸지 않는다).
    /// targetStudentIds가 null이면 대상 학생은 그대로 둔다.
    /// </summary>
    public void Update(Assignment a, IReadOnlyList<Guid>? targetStudentIds)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var n = Run(c, tx, "UPDATE assignments SET name = $name, assigned_on = $on, settings_json = $settings WHERE id = $id",
            ("$id", a.Id.ToString()), ("$name", a.Name), ("$on", FormatDate(a.AssignedOn)), ("$settings", JsonSerializer.Serialize(a.Settings, Json)));
        if (n == 0) throw new InvalidOperationException("과제를 찾을 수 없습니다.");
        Run(c, tx, "DELETE FROM assignment_classes WHERE assignment_id = $id", ("$id", a.Id.ToString()));
        WriteClasses(c, tx, a);
        if (targetStudentIds is not null)
        {
            Run(c, tx, "DELETE FROM assignment_targets WHERE assignment_id = $id", ("$id", a.Id.ToString()));
            WriteTargets(c, tx, a.Id, targetStudentIds);
        }
        tx.Commit();
    }

    /// <summary>
    /// 과제와 그 과제에 딸린 기록(쪽·학생 연결·제거본·OCR 실행·답 수정·현재 제출본·파일 이동·현황 전송)을 한 번에 지운다.
    /// 파일은 건드리지 않는다.
    /// </summary>
    public void Delete(Guid assignmentId)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var id = ("$id", (object?)assignmentId.ToString());
        const string pages = "SELECT id FROM scan_pages WHERE assignment_id = $id";
        Run(c, tx, "DELETE FROM ocr_run_pages WHERE run_id IN (SELECT id FROM ocr_runs WHERE assignment_id = $id)", id);
        Run(c, tx, "DELETE FROM ocr_runs WHERE assignment_id = $id", id);
        Run(c, tx, "DELETE FROM redactions WHERE assignment_id = $id", id);
        Run(c, tx, $"DELETE FROM answer_edits WHERE page_id IN ({pages})", id);
        Run(c, tx, $"DELETE FROM file_moves WHERE page_id IN ({pages})", id);
        Run(c, tx, "DELETE FROM current_designations WHERE assignment_id = $id", id);
        Run(c, tx, "DELETE FROM submission_links WHERE assignment_id = $id", id);
        Run(c, tx, "DELETE FROM scan_pages WHERE assignment_id = $id", id);
        Run(c, tx, "DELETE FROM assignment_targets WHERE assignment_id = $id", id);
        Run(c, tx, "DELETE FROM assignment_classes WHERE assignment_id = $id", id);
        Run(c, tx, "DELETE FROM status_pushes WHERE assignment_id = $id", id);
        var n = Run(c, tx, "DELETE FROM assignments WHERE id = $id", id);
        if (n == 0) throw new InvalidOperationException("과제를 찾을 수 없습니다.");
        tx.Commit();
    }

    /// <summary>
    /// 이 과제가 만든 지금의 파일(쪽 작업 사본·개인정보 제거본). 어느 과제든 원본으로 가져온 경로는 빼서 지우지 않게 한다.
    /// 마지막 파일 이동이 끝나지 않았거나 실패한 쪽은 작업 사본 경로를 믿을 수 없으므로 빼 둔다(UnverifiedCopies).
    /// 부르기 전에 FileArchiver.Recover로 끝나지 않은 이동을 먼저 마무리한다.
    /// </summary>
    public IReadOnlyList<string> CreatedFiles(Guid assignmentId)
    {
        using var c = db.Open();
        var id = ("$id", (object?)assignmentId.ToString());
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = Command(c, null, "SELECT source_path FROM scan_pages"))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) sources.Add(r.GetString(0));
        var files = new List<string>();
        void Collect(string sql)
        {
            using var cmd = Command(c, null, sql, id);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                for (var i = 0; i < r.FieldCount; i++)
                    if (!r.IsDBNull(i)) files.Add(r.GetString(i));
        }
        Collect("SELECT working_path FROM scan_pages WHERE assignment_id = $id AND id NOT IN (SELECT id FROM scan_pages p WHERE p.assignment_id = $id AND (SELECT state FROM file_moves m WHERE m.page_id = p.id ORDER BY m.id DESC LIMIT 1) IN ('Planned', 'Failed'))");
        Collect("SELECT redacted_path FROM redactions WHERE assignment_id = $id");
        return files.Where(f => !sources.Contains(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>마지막 파일 이동이 끝나지 않았거나 실패해 작업 사본을 확인할 수 없는 쪽 수(삭제할 때 그 사본은 남긴다).</summary>
    public int UnverifiedCopies(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, "SELECT COUNT(*) FROM (SELECT id FROM scan_pages p WHERE p.assignment_id = $id AND (SELECT state FROM file_moves m WHERE m.page_id = p.id ORDER BY m.id DESC LIMIT 1) IN ('Planned', 'Failed'))", ("$id", assignmentId.ToString()));
        return Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public IReadOnlyList<Assignment> List(Term term)
    {
        using var c = db.Open();
        return Read(c, "WHERE school_year = $y AND semester = $s ORDER BY assigned_on DESC, created_at DESC",
            ("$y", term.SchoolYear), ("$s", term.Semester));
    }

    public Assignment? Get(Guid id)
    {
        using var c = db.Open();
        return Read(c, "WHERE id = $id", ("$id", id.ToString())).SingleOrDefault();
    }

    public IReadOnlyList<Guid> Targets(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, "SELECT student_id FROM assignment_targets WHERE assignment_id = $id", ("$id", assignmentId.ToString()));
        using var r = cmd.ExecuteReader();
        var list = new List<Guid>();
        while (r.Read()) list.Add(Guid.Parse(r.GetString(0)));
        return list;
    }

    public void SetTargets(Guid assignmentId, IReadOnlyList<Guid> studentIds)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        Run(c, tx, "DELETE FROM assignment_targets WHERE assignment_id = $id", ("$id", assignmentId.ToString()));
        WriteTargets(c, tx, assignmentId, studentIds);
        tx.Commit();
    }

    public void AddPages(IReadOnlyList<ScanPage> pages)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var now = Now();
        foreach (var p in pages)
            Run(c, tx, """
                INSERT INTO scan_pages (id, assignment_id, sequence, source_path, source_page_index, working_path, starts_submission, imported_at)
                VALUES ($id, $a, $seq, $src, $idx, $work, $start, $now)
                """,
                ("$id", p.Id.ToString()), ("$a", p.AssignmentId.ToString()), ("$seq", p.Sequence), ("$src", p.SourcePath),
                ("$idx", p.SourcePageIndex), ("$work", p.WorkingPath), ("$start", p.StartsSubmission ? 1 : 0), ("$now", now));
        tx.Commit();
    }

    public IReadOnlyList<ScanPage> Pages(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, """
            SELECT id, sequence, source_path, source_page_index, working_path, starts_submission, attached_to, attached_slot
            FROM scan_pages WHERE assignment_id = $a ORDER BY sequence
            """, ("$a", assignmentId.ToString()));
        using var r = cmd.ExecuteReader();
        var list = new List<ScanPage>();
        while (r.Read())
            list.Add(new ScanPage(Guid.Parse(r.GetString(0)), assignmentId, r.GetInt32(1), r.GetString(2),
                r.IsDBNull(3) ? null : r.GetInt32(3), r.GetString(4), r.GetInt32(5) != 0,
                r.IsDBNull(6) ? null : Guid.Parse(r.GetString(6)), r.IsDBNull(7) ? null : r.GetInt32(7)));
        return list;
    }

    /// <summary>누락 쪽을 기존 제출 건(열쇠)의 정한 자리(1부터, null이면 끝)에 붙인다. 열쇠가 null이면 떼어 낸다.</summary>
    public void SetAttachedTo(Guid pageId, Guid? submissionKey, int? slot = null)
    {
        using var c = db.Open();
        Run(c, null, "UPDATE scan_pages SET attached_to = $t, attached_slot = $s WHERE id = $id",
            ("$t", submissionKey?.ToString()), ("$s", submissionKey is null ? null : slot), ("$id", pageId.ToString()));
    }

    public void SetStartsSubmission(Guid pageId, bool value)
    {
        using var c = db.Open();
        Run(c, null, "UPDATE scan_pages SET starts_submission = $v WHERE id = $id", ("$v", value ? 1 : 0), ("$id", pageId.ToString()));
    }

    private static void WriteClasses(SqliteConnection c, SqliteTransaction tx, Assignment a)
    {
        for (var i = 0; i < a.ClassLabels.Count; i++)
            Run(c, tx, "INSERT INTO assignment_classes (assignment_id, position, class_label) VALUES ($id, $p, $label)",
                ("$id", a.Id.ToString()), ("$p", i), ("$label", a.ClassLabels[i]));
    }

    private static void WriteTargets(SqliteConnection c, SqliteTransaction tx, Guid id, IReadOnlyList<Guid> studentIds)
    {
        // 그 과제 학기 명단에 있는 학생만 넣는다(그사이 명단에서 지운 학생이 다시 대상이 되지 않게).
        foreach (var sid in studentIds.Distinct())
            Run(c, tx, """
                INSERT INTO assignment_targets (assignment_id, student_id)
                SELECT $id, $sid WHERE EXISTS (
                    SELECT 1 FROM roster_entries r JOIN assignments a ON a.school_year = r.school_year AND a.semester = r.semester
                    WHERE a.id = $id AND r.student_id = $sid)
                """,
                ("$id", id.ToString()), ("$sid", sid.ToString()));
    }

    private static List<Assignment> Read(SqliteConnection c, string where, params (string, object?)[] args)
    {
        var rows = new List<(Guid Id, Term Term, string Name, DateOnly On, AssignmentSettings Settings, string? Folder)>();
        using (var cmd = Command(c, null, $"SELECT id, school_year, semester, name, assigned_on, settings_json, folder_name FROM assignments {where}", args))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                rows.Add((Guid.Parse(r.GetString(0)), new Term(r.GetInt32(1), r.GetInt32(2)), r.GetString(3),
                    ParseDate(r.GetString(4)),
                    JsonSerializer.Deserialize<AssignmentSettings>(r.GetString(5), Json)
                        ?? throw new InvalidDataException("과제 설정을 읽을 수 없습니다."),
                    r.IsDBNull(6) ? null : r.GetString(6)));
            }
        }

        var result = new List<Assignment>(rows.Count);
        foreach (var row in rows)
        {
            using var cmd = Command(c, null, "SELECT class_label FROM assignment_classes WHERE assignment_id = $id ORDER BY position", ("$id", row.Id.ToString()));
            using var r = cmd.ExecuteReader();
            var classes = new List<string>();
            while (r.Read()) classes.Add(r.GetString(0));
            result.Add(new Assignment(row.Id, row.Term, row.Name, row.On, classes, row.Settings, row.Folder));
        }
        return result;
    }
}
