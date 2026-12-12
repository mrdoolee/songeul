using Microsoft.Data.Sqlite;

namespace Songeul.Infrastructure.Storage;

/// <summary>앱 SQLite 파일. 스키마는 schema_version 기준으로 한 번씩만 적용한다.</summary>
public sealed class Database(string path)
{
    public string Path { get; } = path;

    public static string DefaultPath => System.IO.Path.Combine(Songeul.Core.AppPaths.DataRoot, "app.db");

    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE terms (
            school_year INTEGER NOT NULL,
            semester INTEGER NOT NULL,
            PRIMARY KEY (school_year, semester)
        );
        CREATE TABLE students (
            id TEXT PRIMARY KEY
        );
        CREATE TABLE roster_entries (
            student_id TEXT NOT NULL REFERENCES students(id),
            school_year INTEGER NOT NULL,
            semester INTEGER NOT NULL,
            student_number TEXT NOT NULL,
            name TEXT NOT NULL,
            grade INTEGER NULL,
            class_no INTEGER NULL,
            number INTEGER NULL,
            class_label TEXT NOT NULL,
            enrolled_on TEXT NULL,
            withdrawn_on TEXT NULL,
            PRIMARY KEY (student_id, school_year, semester),
            UNIQUE (school_year, semester, student_number),
            FOREIGN KEY (school_year, semester) REFERENCES terms(school_year, semester)
        );
        """,
        """
        CREATE TABLE roster_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            student_id TEXT NOT NULL REFERENCES students(id),
            school_year INTEGER NOT NULL,
            semester INTEGER NOT NULL,
            kind TEXT NOT NULL,
            effective_on TEXT NOT NULL,
            recorded_at TEXT NOT NULL
        );
        """,
        """
        CREATE TABLE assignments (
            id TEXT PRIMARY KEY,
            school_year INTEGER NOT NULL,
            semester INTEGER NOT NULL,
            name TEXT NOT NULL,
            assigned_on TEXT NOT NULL,
            settings_json TEXT NOT NULL,
            created_at TEXT NOT NULL,
            FOREIGN KEY (school_year, semester) REFERENCES terms(school_year, semester)
        );
        CREATE TABLE assignment_classes (
            assignment_id TEXT NOT NULL REFERENCES assignments(id),
            position INTEGER NOT NULL,
            class_label TEXT NOT NULL,
            PRIMARY KEY (assignment_id, class_label)
        );
        CREATE TABLE assignment_targets (
            assignment_id TEXT NOT NULL REFERENCES assignments(id),
            student_id TEXT NOT NULL,
            PRIMARY KEY (assignment_id, student_id)
        );
        """,
        """
        CREATE TABLE scan_pages (
            id TEXT PRIMARY KEY,
            assignment_id TEXT NOT NULL REFERENCES assignments(id),
            sequence INTEGER NOT NULL,
            source_path TEXT NOT NULL,
            source_page_index INTEGER NULL,
            working_path TEXT NOT NULL,
            starts_submission INTEGER NOT NULL DEFAULT 0,
            imported_at TEXT NOT NULL,
            UNIQUE (assignment_id, sequence)
        );
        """,
        """
        ALTER TABLE assignments ADD COLUMN folder_name TEXT NULL;
        """,
        """
        CREATE TABLE submission_links (
            assignment_id TEXT NOT NULL REFERENCES assignments(id),
            first_page_id TEXT NOT NULL,
            student_id TEXT NULL,
            auto_student_id TEXT NULL,
            status TEXT NOT NULL,
            reading_json TEXT NOT NULL,
            note TEXT NULL,
            updated_at TEXT NOT NULL,
            PRIMARY KEY (assignment_id, first_page_id)
        );
        """,
        """
        ALTER TABLE submission_links ADD COLUMN auto_applied INTEGER NOT NULL DEFAULT 0;
        """,
        """
        CREATE TABLE redactions (
            page_id TEXT PRIMARY KEY,
            assignment_id TEXT NOT NULL REFERENCES assignments(id),
            code TEXT NOT NULL UNIQUE,
            extra_rects_json TEXT NOT NULL,
            applied_rects_json TEXT NOT NULL,
            redacted_path TEXT NULL,
            approved INTEGER NOT NULL DEFAULT 0,
            held INTEGER NOT NULL DEFAULT 0,
            updated_at TEXT NOT NULL
        );
        CREATE TABLE ocr_runs (
            id TEXT PRIMARY KEY,
            assignment_id TEXT NOT NULL REFERENCES assignments(id),
            engine TEXT NOT NULL,
            model TEXT NOT NULL,
            effort TEXT NULL,
            status TEXT NOT NULL,
            pause_reason TEXT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE TABLE ocr_run_pages (
            run_id TEXT NOT NULL REFERENCES ocr_runs(id),
            page_id TEXT NOT NULL,
            position INTEGER NOT NULL,
            state TEXT NOT NULL,
            retries INTEGER NOT NULL DEFAULT 0,
            next_attempt_at TEXT NULL,
            error TEXT NULL,
            result_json TEXT NULL,
            actual_model TEXT NULL,
            input_tokens INTEGER NULL,
            output_tokens INTEGER NULL,
            sent_at TEXT NULL,
            finished_at TEXT NULL,
            PRIMARY KEY (run_id, page_id)
        );
        CREATE INDEX ocr_run_pages_page ON ocr_run_pages(page_id, state);
        """,
        """
        ALTER TABLE redactions ADD COLUMN approved_sha TEXT NULL;
        UPDATE redactions SET approved = 0;
        """,
        """
        ALTER TABLE scan_pages ADD COLUMN attached_to TEXT NULL;
        CREATE TABLE answer_edits (
            page_id TEXT NOT NULL,
            label TEXT NOT NULL,
            text TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            PRIMARY KEY (page_id, label)
        );
        CREATE TABLE current_designations (
            assignment_id TEXT NOT NULL REFERENCES assignments(id),
            student_id TEXT NOT NULL,
            first_page_id TEXT NOT NULL,
            PRIMARY KEY (assignment_id, student_id)
        );
        CREATE TABLE file_moves (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            page_id TEXT NOT NULL,
            from_path TEXT NOT NULL,
            to_path TEXT NOT NULL,
            state TEXT NOT NULL,
            error TEXT NULL,
            created_at TEXT NOT NULL
        );
        """,
        """
        ALTER TABLE file_moves ADD COLUMN sha TEXT NULL;
        """,
        """
        CREATE TABLE lookup_codes (
            student_id TEXT NOT NULL,
            school_year INTEGER NOT NULL,
            semester INTEGER NOT NULL,
            public_id TEXT NOT NULL UNIQUE,
            code_protected TEXT NULL,
            code_hash TEXT NULL,
            issued_at TEXT NULL,
            revoked_at TEXT NULL,
            PRIMARY KEY (student_id, school_year, semester)
        );
        CREATE TABLE status_pushes (
            assignment_id TEXT PRIMARY KEY,
            payload_hash TEXT NOT NULL,
            pushed_at TEXT NOT NULL
        );
        """,
        """
        ALTER TABLE lookup_codes ADD COLUMN deployment TEXT NULL;
        ALTER TABLE lookup_codes ADD COLUMN pending_protected TEXT NULL;
        """,
        // 학생 조회 링크 방식(2: 조회코드와 학번을 함께 해시)과 학생 페이지에 보일 과제·순서
        """
        ALTER TABLE lookup_codes ADD COLUMN link_version INTEGER NOT NULL DEFAULT 1;
        CREATE TABLE lookup_layout (
            school_year INTEGER NOT NULL,
            semester INTEGER NOT NULL,
            assignment_id TEXT NOT NULL,
            position INTEGER NOT NULL,
            visible INTEGER NOT NULL,
            PRIMARY KEY (school_year, semester, assignment_id)
        );
        """,
        // 링크를 발급한 학번(명단에서 학번이 바뀌면 다시 발급)과, 앱에서 지운 과제 중 시트에서 아직 지우지 못한 것
        """
        ALTER TABLE lookup_codes ADD COLUMN issued_number TEXT NULL;
        CREATE TABLE lookup_pending_removals (
            school_year INTEGER NOT NULL,
            semester INTEGER NOT NULL,
            sheet_id TEXT NOT NULL,
            deployment TEXT NOT NULL,
            PRIMARY KEY (school_year, semester, sheet_id, deployment)
        );
        """,
        // 누락 쪽을 붙일 자리(제출 건 안 몇 쪽째). 3쪽 이상 과제에서 가운데 쪽이 빠졌을 때 쓴다.
        """
        ALTER TABLE scan_pages ADD COLUMN attached_slot INTEGER NULL;
        """,
    ];

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path,
            Pooling = false,
            ForeignKeys = true,
        }.ToString());
        connection.Open();
        return connection;
    }

    public void Migrate()
    {
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var connection = Open();
        Execute(connection, null, "CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL)");
        using var read = connection.CreateCommand();
        read.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_version";
        var current = Convert.ToInt32(read.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);

        for (var v = current; v < Migrations.Length; v++)
        {
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, Migrations[v]);
            Execute(connection, tx, $"INSERT INTO schema_version (version) VALUES ({v + 1})");
            tx.Commit();
        }
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction? tx, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
