using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Tests.Storage;

public sealed class AssignmentRepositoryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"songeul-asg-{Guid.NewGuid():N}.db");
    private readonly AssignmentRepository _repo;
    private readonly Database _db;
    private static readonly Term T1 = new(2026, 1);
    private static readonly Term T2 = new(2026, 2);

    public AssignmentRepositoryTests()
    {
        var db = new Database(_path);
        db.Migrate();
        _db = db;
        var roster = new RosterRepository(db);
        roster.AddTerm(T1);
        roster.AddTerm(T2);
        _repo = new AssignmentRepository(db);
    }

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private static Assignment Sample(Term term, string name = "IV-1-3") => new(
        Guid.NewGuid(), term, name, new DateOnly(2026, 5, 10), ["2-2", "2-6"],
        new AssignmentSettings(2, 2,
        [
            new Region(RegionKind.StudentNumber, 0, new NormalizedRect(0.72, 0.17, 0.2, 0.03)),
            new Region(RegionKind.Name, 0, new NormalizedRect(0.72, 0.2, 0.2, 0.03)),
            new Region(RegionKind.Privacy, 1, new NormalizedRect(0.7, 0.1, 0.25, 0.15)),
        ]));

    private static void Exec(Microsoft.Data.Sqlite.SqliteConnection c, string sql, params (string Name, object Value)[] args)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Created_files_lists_working_copies_and_redactions_but_not_sources()
    {
        var a = Sample(T1, "파일 과제");
        _repo.Create(a, []);
        var page = new Songeul.Core.Scans.ScanPage(Guid.NewGuid(), a.Id, 1, @"C:\원본\a.jpg", null, @"C:\work\a.jpg", false);
        var same = new Songeul.Core.Scans.ScanPage(Guid.NewGuid(), a.Id, 2, @"C:\work\b.jpg", null, @"C:\work\b.jpg", false);
        _repo.AddPages([page, same]);
        using (var c = _db.Open())
            Exec(c, "INSERT INTO redactions (page_id, assignment_id, code, extra_rects_json, applied_rects_json, redacted_path, updated_at) VALUES ($p, $a, 'x', '[]', '[]', $r, 'now')",
                ("$p", page.Id.ToString()), ("$a", a.Id.ToString()), ("$r", @"C:\work\제거본\x.png"));

        Assert.Equal([@"C:\work\a.jpg", @"C:\work\제거본\x.png"], _repo.CreatedFiles(a.Id));
    }

    [Fact]
    public void Created_files_skip_paths_another_assignment_imported_and_report_pending_moves()
    {
        var a = Sample(T1, "A");
        var b = Sample(T1, "B");
        _repo.Create(a, []);
        _repo.Create(b, []);
        var pa = new Songeul.Core.Scans.ScanPage(Guid.NewGuid(), a.Id, 1, @"C:\원본\a.jpg", null, @"C:\work\A\처리됨\a.jpg", false);
        _repo.AddPages([pa]);
        // B가 A의 작업 사본을 원본으로 가져왔다
        _repo.AddPages([new Songeul.Core.Scans.ScanPage(Guid.NewGuid(), b.Id, 1, @"C:\work\A\처리됨\a.jpg", null, @"C:\work\B\b.jpg", false)]);
        using (var c = _db.Open())
            Exec(c, "INSERT INTO file_moves (page_id, from_path, to_path, state, created_at) VALUES ($p, $f, $t, 'Planned', 'now')",
                ("$p", pa.Id.ToString()), ("$f", @"C:\work\A\처리전\a.jpg"), ("$t", @"C:\work\A\처리됨\a.jpg"));

        Assert.Empty(_repo.CreatedFiles(a.Id));   // 지금 사본 경로는 B의 원본이라 지우지 않는다
        Assert.Equal(1, _repo.UnverifiedCopies(a.Id));
        Assert.Equal(0, _repo.UnverifiedCopies(b.Id));
    }

    [Fact]
    public void Created_files_leave_out_copies_whose_last_move_failed()
    {
        var a = Sample(T1, "실패 이동");
        _repo.Create(a, []);
        var ok = new Songeul.Core.Scans.ScanPage(Guid.NewGuid(), a.Id, 1, @"C:\원본\1.jpg", null, @"C:\work\처리됨\1.jpg", false);
        var bad = new Songeul.Core.Scans.ScanPage(Guid.NewGuid(), a.Id, 2, @"C:\원본\2.jpg", null, @"C:\work\처리전\2.jpg", false);
        _repo.AddPages([ok, bad]);
        using (var c = _db.Open())
        {
            // 한 번 실패했다가 다시 옮겨 끝난 쪽은 믿고, 마지막이 실패인 쪽은 뺀다.
            Exec(c, "INSERT INTO file_moves (page_id, from_path, to_path, state, created_at) VALUES ($p, 'x', 'y', 'Failed', 'now')", ("$p", ok.Id.ToString()));
            Exec(c, "INSERT INTO file_moves (page_id, from_path, to_path, state, created_at) VALUES ($p, 'x', 'y', 'Done', 'now')", ("$p", ok.Id.ToString()));
            Exec(c, "INSERT INTO file_moves (page_id, from_path, to_path, state, created_at) VALUES ($p, 'x', 'y', 'Failed', 'now')", ("$p", bad.Id.ToString()));
        }

        Assert.Equal([@"C:\work\처리됨\1.jpg"], _repo.CreatedFiles(a.Id));
        Assert.Equal(1, _repo.UnverifiedCopies(a.Id));
    }

    [Fact]
    public void Delete_removes_assignment_and_its_records_but_keeps_other_assignments()
    {
        var gone = Sample(T1, "지울 과제");
        var kept = Sample(T1, "남길 과제");
        var student = RosterStudent(T1);
        _repo.Create(gone, [student]);
        _repo.Create(kept, [student]);
        var links = new LinkRepository(_db);
        Guid Seed(Assignment a)
        {
            var page = new Songeul.Core.Scans.ScanPage(Guid.NewGuid(), a.Id, 1, "src.jpg", null, $"{a.Id:N}.jpg", false);
            _repo.AddPages([page]);
            links.Confirm(a.Id, page.Id, null);
            links.Designate(a.Id, student, page.Id);
            using var c = _db.Open();
            var run = Guid.NewGuid().ToString();
            Exec(c, "INSERT INTO redactions (page_id, assignment_id, code, extra_rects_json, applied_rects_json, updated_at) VALUES ($p, $a, $code, '[]', '[]', 'now')",
                ("$p", page.Id.ToString()), ("$a", a.Id.ToString()), ("$code", Guid.NewGuid().ToString("N")));
            Exec(c, "INSERT INTO ocr_runs (id, assignment_id, engine, model, status, created_at, updated_at) VALUES ($r, $a, 'Claude', 'm', 'Done', 'now', 'now')",
                ("$r", run), ("$a", a.Id.ToString()));
            Exec(c, "INSERT INTO ocr_run_pages (run_id, page_id, position, state) VALUES ($r, $p, 0, 'Done')", ("$r", run), ("$p", page.Id.ToString()));
            Exec(c, "INSERT INTO answer_edits (page_id, label, text, updated_at) VALUES ($p, '1번', 'x', 'now')", ("$p", page.Id.ToString()));
            Exec(c, "INSERT INTO file_moves (page_id, from_path, to_path, state, created_at) VALUES ($p, 'a', 'b', 'Done', 'now')", ("$p", page.Id.ToString()));
            Exec(c, "INSERT INTO status_pushes (assignment_id, payload_hash, pushed_at) VALUES ($a, 'h', 'now')", ("$a", a.Id.ToString()));
            return page.Id;
        }
        var gonePage = Seed(gone);
        var keptPage = Seed(kept);

        _repo.Delete(gone.Id);

        Assert.Null(_repo.Get(gone.Id));
        Assert.Equal(["남길 과제"], _repo.List(T1).Select(a => a.Name));
        Assert.Empty(_repo.Pages(gone.Id));
        Assert.Empty(links.List(gone.Id));
        Assert.Single(_repo.Pages(kept.Id));
        Assert.Single(links.List(kept.Id));
        Assert.Equal([student], _repo.Targets(kept.Id));
        using var check = _db.Open();
        long Count(string sql, Guid id)
        {
            using var cmd = check.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$id", id.ToString());
            return (long)cmd.ExecuteScalar()!;
        }
        foreach (var (sql, gid, kid) in new[]
        {
            ("SELECT COUNT(*) FROM redactions WHERE page_id = $id", gonePage, keptPage),
            ("SELECT COUNT(*) FROM ocr_run_pages WHERE page_id = $id", gonePage, keptPage),
            ("SELECT COUNT(*) FROM answer_edits WHERE page_id = $id", gonePage, keptPage),
            ("SELECT COUNT(*) FROM file_moves WHERE page_id = $id", gonePage, keptPage),
            ("SELECT COUNT(*) FROM ocr_runs WHERE assignment_id = $id", gone.Id, kept.Id),
            ("SELECT COUNT(*) FROM status_pushes WHERE assignment_id = $id", gone.Id, kept.Id),
            ("SELECT COUNT(*) FROM current_designations WHERE assignment_id = $id", gone.Id, kept.Id),
            ("SELECT COUNT(*) FROM assignment_classes WHERE assignment_id = $id", gone.Id, kept.Id),
            ("SELECT COUNT(*) FROM assignment_targets WHERE assignment_id = $id", gone.Id, kept.Id),
        })
        {
            Assert.Equal(0, Count(sql, gid));
            Assert.True(Count(sql, kid) > 0, sql);
        }
    }

    [Fact]
    public void Create_and_get_round_trip()
    {
        var a = Sample(T1);
        _repo.Create(a, []);

        var loaded = _repo.Get(a.Id)!;

        Assert.Equal(a.Name, loaded.Name);
        Assert.Equal(a.Term, loaded.Term);
        Assert.Equal(a.AssignedOn, loaded.AssignedOn);
        Assert.Equal(a.ClassLabels, loaded.ClassLabels);
        Assert.Equal(2, loaded.Settings.PagesPerSubmission);
        Assert.Equal(2, loaded.Settings.FixedGrade);
        Assert.Equal(a.Settings.Regions, loaded.Settings.Regions);
    }

    [Fact]
    public void Settings_saved_before_questions_existed_load_with_no_questions()
    {
        var a = Sample(T1);
        _repo.Create(a, []);
        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "UPDATE assignments SET settings_json = '{\"PagesPerSubmission\":1,\"FixedGrade\":null,\"Regions\":[]}'";
            cmd.ExecuteNonQuery();
        }
        Assert.Empty(_repo.Get(a.Id)!.Settings.Questions);
    }

    [Fact]
    public void Questions_round_trip()
    {
        var a = Sample(T1) is var s ? s with { Settings = new AssignmentSettings(1, null, [], [new QuestionSpec("1", "O/X")]) } : null!;
        _repo.Create(a, []);
        Assert.Equal([new QuestionSpec("1", "O/X")], _repo.Get(a.Id)!.Settings.Questions);
    }

    [Fact]
    public void Question_areas_and_observation_names_round_trip()
    {
        QuestionSpec q = new("탐구 질문", "한 문장", "탐구 질문", new QuestionArea(1, new NormalizedRect(0.05, 0.2, 0.9, 0.25)));
        var a = Sample(T1) with { Settings = new AssignmentSettings(2, null, [], [q]) };
        _repo.Create(a, []);
        Assert.Equal([q], _repo.Get(a.Id)!.Settings.Questions);
    }

    [Fact]
    public void Unknown_id_returns_null() => Assert.Null(_repo.Get(Guid.NewGuid()));

    [Fact]
    public void List_is_term_scoped()
    {
        _repo.Create(Sample(T1, "가"), []);
        _repo.Create(Sample(T2, "나"), []);
        Assert.Equal(["가"], _repo.List(T1).Select(a => a.Name));
    }

    [Fact]
    public void Targets_round_trip_and_replace()
    {
        var a = Sample(T1);
        Guid s1 = RosterStudent(T1), s2 = RosterStudent(T1);
        _repo.Create(a, [s1, s2, Guid.NewGuid()]);   // 명단에 없는 학생은 대상이 되지 않는다
        Assert.Equal(new[] { s1, s2 }.Order(), _repo.Targets(a.Id).Order());

        _repo.SetTargets(a.Id, [s2]);
        Assert.Equal([s2], _repo.Targets(a.Id));
    }

    [Fact]
    public void Folder_name_round_trips_and_survives_rename()
    {
        var a = Sample(T1) with { FolderName = "IV-1-3" };
        _repo.Create(a, []);
        _repo.Update(a with { Name = "새 이름", FolderName = "무시됨" });

        var loaded = _repo.Get(a.Id)!;
        Assert.Equal("새 이름", loaded.Name);
        Assert.Equal("IV-1-3", loaded.FolderName);
    }

    [Fact]
    public void Update_keeps_targets()
    {
        var a = Sample(T1);
        var s1 = RosterStudent(T1);
        _repo.Create(a, [s1]);

        _repo.Update(a with { Name = "바뀐 이름", ClassLabels = ["2-2"] });

        var loaded = _repo.Get(a.Id)!;
        Assert.Equal("바뀐 이름", loaded.Name);
        Assert.Equal(["2-2"], loaded.ClassLabels);
        Assert.Equal([s1], _repo.Targets(a.Id));
    }

    private int _nextNumber = 1;

    /// <summary>학기 명단에 학생 한 명을 넣는다(대상 학생은 그 학기 명단 학생만 저장된다).</summary>
    private Guid RosterStudent(Term term)
    {
        var id = Guid.NewGuid();
        var number = _nextNumber++;
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO terms (school_year, semester) VALUES ($y, $s);
            INSERT INTO students (id) VALUES ($id);
            INSERT INTO roster_entries (student_id, school_year, semester, student_number, name, class_label)
            VALUES ($id, $y, $s, $sn, '가상', '2-2');
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$y", term.SchoolYear);
        cmd.Parameters.AddWithValue("$s", term.Semester);
        cmd.Parameters.AddWithValue("$sn", $"22{number:00}");
        cmd.ExecuteNonQuery();
        return id;
    }
}
