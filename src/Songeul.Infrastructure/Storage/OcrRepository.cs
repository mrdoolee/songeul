using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Songeul.Core.Assignments;
using Songeul.Core.Ocr;
using static Songeul.Infrastructure.Storage.SqlHelpers;

namespace Songeul.Infrastructure.Storage;

/// <summary>개인정보 제거본, OCR 실행, 실행 안 쪽별 전송 상태와 결과 저장소.</summary>
public sealed class OcrRepository(Database db)
{
    public const string InterruptedReason = "앱이 종료되어 멈췄습니다. 보내던 쪽은 결과 미확인으로 표시했습니다.";
    public const string MovedNote = "남은 쪽을 다른 실행으로 옮겼습니다.";

    // ---- 제거본 ----

    public IReadOnlyList<PageRedaction> Redactions(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, """
            SELECT page_id, code, extra_rects_json, applied_rects_json, redacted_path, approved_sha, held
            FROM redactions WHERE assignment_id = $a
            """, ("$a", assignmentId.ToString()));
        using var r = cmd.ExecuteReader();
        var list = new List<PageRedaction>();
        while (r.Read())
            list.Add(new PageRedaction(Guid.Parse(r.GetString(0)), assignmentId, r.GetString(1),
                Rects(r.GetString(2)), Rects(r.GetString(3)), r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5), r.GetInt32(6) != 0));
        return list;
    }

    public void SaveRedaction(PageRedaction p)
    {
        using var c = db.Open();
        Run(c, null, """
            INSERT INTO redactions (page_id, assignment_id, code, extra_rects_json, applied_rects_json, redacted_path, approved, approved_sha, held, updated_at)
            VALUES ($p, $a, $code, $extra, $applied, $path, $approved, $sha, $held, $now)
            ON CONFLICT (page_id) DO UPDATE SET
                extra_rects_json = excluded.extra_rects_json, applied_rects_json = excluded.applied_rects_json,
                redacted_path = excluded.redacted_path, approved = excluded.approved, approved_sha = excluded.approved_sha,
                held = excluded.held, updated_at = excluded.updated_at
            """,
            ("$p", p.PageId.ToString()), ("$a", p.AssignmentId.ToString()), ("$code", p.Code),
            ("$extra", JsonSerializer.Serialize(p.ExtraRects)), ("$applied", JsonSerializer.Serialize(p.AppliedRects)),
            ("$path", p.RedactedPath), ("$approved", p.Approved ? 1 : 0), ("$sha", p.ApprovedSha), ("$held", p.Held ? 1 : 0), ("$now", Now()));
    }

    private static IReadOnlyList<NormalizedRect> Rects(string json)
        => JsonSerializer.Deserialize<List<NormalizedRect>>(json) ?? [];

    // ---- 실행 ----

    /// <summary>
    /// 새 실행을 만든다. 다른 실행에서 아직 끝나지 않은 같은 쪽(대기·실패·결과 미확인)은 Moved로 바꿔 두 번 보내지 않는다.
    /// </summary>
    public OcrRun CreateRun(Guid assignmentId, OcrRunSettings settings, IReadOnlyList<Guid> pageIds)
    {
        if (pageIds.Count == 0) throw new ArgumentException("보낼 쪽이 없습니다.", nameof(pageIds));
        var run = new OcrRun(Guid.NewGuid(), assignmentId, settings, OcrRunStatus.Running, null, DateTime.Now);
        using var c = db.Open();
        using var tx = c.BeginTransaction(System.Data.IsolationLevel.Serializable);
        var now = Now();
        Run(c, tx, """
            INSERT INTO ocr_runs (id, assignment_id, engine, model, effort, status, pause_reason, created_at, updated_at)
            VALUES ($id, $a, $engine, $model, $effort, $status, NULL, $now, $now)
            """,
            ("$id", run.Id.ToString()), ("$a", assignmentId.ToString()), ("$engine", settings.Engine.ToString()),
            ("$model", settings.Model), ("$effort", settings.Effort), ("$status", run.Status.ToString()), ("$now", now));
        for (var i = 0; i < pageIds.Count; i++)
        {
            var pid = pageIds[i].ToString();
            Run(c, tx, """
                UPDATE ocr_run_pages SET state = 'Moved', error = $note, finished_at = $now
                WHERE page_id = $p AND state IN ('Pending', 'Waiting', 'Failed', 'Unknown')
                """, ("$p", pid), ("$note", MovedNote), ("$now", now));
            Run(c, tx, "INSERT INTO ocr_run_pages (run_id, page_id, position, state) VALUES ($r, $p, $i, 'Pending')",
                ("$r", run.Id.ToString()), ("$p", pid), ("$i", i));
        }
        // 옮긴 뒤 보낼 쪽이 남지 않은 실행은 끝난 것으로 둔다.
        Run(c, tx, """
            UPDATE ocr_runs SET status = 'Completed', updated_at = $now
            WHERE assignment_id = $a AND id <> $id AND status <> 'Completed'
              AND NOT EXISTS (SELECT 1 FROM ocr_run_pages p WHERE p.run_id = ocr_runs.id AND p.state IN ('Pending', 'Sending', 'Waiting', 'Unknown', 'Failed'))
            """, ("$a", assignmentId.ToString()), ("$id", run.Id.ToString()), ("$now", now));
        tx.Commit();
        return run;
    }

    public IReadOnlyList<OcrRun> Runs(Guid assignmentId)
    {
        using var c = db.Open();
        return ReadRuns(c, "WHERE assignment_id = $a ORDER BY created_at DESC", ("$a", assignmentId.ToString()));
    }

    public OcrRun? GetRun(Guid runId)
    {
        using var c = db.Open();
        return ReadRuns(c, "WHERE id = $id", ("$id", runId.ToString())).SingleOrDefault();
    }

    private static List<OcrRun> ReadRuns(SqliteConnection c, string where, params (string, object?)[] args)
    {
        using var cmd = Command(c, null, $"SELECT id, assignment_id, engine, model, effort, status, pause_reason, created_at FROM ocr_runs {where}", args);
        using var r = cmd.ExecuteReader();
        var list = new List<OcrRun>();
        while (r.Read())
            list.Add(new OcrRun(Guid.Parse(r.GetString(0)), Guid.Parse(r.GetString(1)),
                new OcrRunSettings(Enum.Parse<EngineKind>(r.GetString(2)), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)),
                Enum.Parse<OcrRunStatus>(r.GetString(5)), r.IsDBNull(6) ? null : r.GetString(6), ParseTime(r.GetString(7))));
        return list;
    }

    public IReadOnlyList<OcrRunPage> RunPages(Guid runId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, """
            SELECT page_id, position, state, retries, next_attempt_at, error, result_json, actual_model, input_tokens, output_tokens
            FROM ocr_run_pages WHERE run_id = $r ORDER BY position
            """, ("$r", runId.ToString()));
        using var r = cmd.ExecuteReader();
        var list = new List<OcrRunPage>();
        while (r.Read())
        {
            var result = r.IsDBNull(6) ? null : OcrSchema.TryParse(r.GetString(6));
            var usage = r.IsDBNull(7) && r.IsDBNull(8) && r.IsDBNull(9) ? null
                : new OcrUsage(r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetInt64(8), r.IsDBNull(9) ? null : r.GetInt64(9));
            list.Add(new OcrRunPage(runId, Guid.Parse(r.GetString(0)), r.GetInt32(1), Enum.Parse<OcrPageState>(r.GetString(2)),
                r.GetInt32(3), r.IsDBNull(4) ? null : ParseTime(r.GetString(4)), r.IsDBNull(5) ? null : r.GetString(5), result, usage));
        }
        return list;
    }

    /// <summary>호출 직전에 저장한다. 앱이 이 상태로 끝나면 다음 시작 때 결과 미확인이 된다.</summary>
    public void MarkSending(Guid runId, Guid pageId)
        => SetPage(runId, pageId, "state = 'Sending', sent_at = $now, error = NULL", []);

    /// <summary>
    /// 결과와 완료 상태를 한 번에 저장한다. 그 쪽이 아직 보내는 중(Sending)일 때만 저장하고, 저장했으면 true
    /// (다른 실행으로 옮겨졌거나 결과 미확인으로 바뀐 뒤 늦게 온 결과는 덮어쓰지 않는다).
    /// </summary>
    public bool SaveSuccess(Guid runId, Guid pageId, OcrPageResult result, OcrUsage usage)
    {
        using var c = db.Open();
        return Run(c, null, """
            UPDATE ocr_run_pages SET state = 'Done', result_json = $json, actual_model = $model, input_tokens = $in, output_tokens = $out,
                error = NULL, next_attempt_at = NULL, finished_at = $now
            WHERE run_id = $r AND page_id = $p AND state = 'Sending'
            """,
            ("$json", OcrSchema.Serialize(result)), ("$model", usage.ActualModel), ("$in", usage.InputTokens), ("$out", usage.OutputTokens),
            ("$now", Now()), ("$r", runId.ToString()), ("$p", pageId.ToString())) > 0;
    }

    /// <summary>쪽별로 가장 최근 실행(옮긴 쪽 제외)에서의 상태.</summary>
    public IReadOnlyDictionary<Guid, OcrPageState> LatestStates(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, """
            SELECT p.page_id, p.state FROM ocr_run_pages p JOIN ocr_runs r ON r.id = p.run_id
            WHERE r.assignment_id = $a AND p.state <> 'Moved'
            ORDER BY r.created_at
            """, ("$a", assignmentId.ToString()));
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<Guid, OcrPageState>();
        while (r.Read()) map[Guid.Parse(r.GetString(0))] = Enum.Parse<OcrPageState>(r.GetString(1));
        return map;
    }

    /// <summary>예외로 끝난 실행에서 보내는 중으로 남은 쪽을 결과 미확인으로 바꾼다.</summary>
    public int ResolveSending(Guid runId, string error)
    {
        using var c = db.Open();
        return Run(c, null, "UPDATE ocr_run_pages SET state = 'Unknown', error = $e, finished_at = $now WHERE run_id = $r AND state = 'Sending'",
            ("$e", error), ("$now", Now()), ("$r", runId.ToString()));
    }

    /// <summary>보내지 못했거나 거절된 쪽을 다시 보낼 차례로 둔다(한도·인증으로 멈출 때).</summary>
    public void MarkPending(Guid runId, Guid pageId, string? error)
        => SetPage(runId, pageId, "state = 'Pending', error = $e, next_attempt_at = NULL", [("$e", error)]);

    public void MarkFailed(Guid runId, Guid pageId, string error)
        => SetPage(runId, pageId, "state = 'Failed', error = $e, next_attempt_at = NULL, finished_at = $now", [("$e", error)]);

    /// <summary>보낸 뒤 응답을 못 받은 쪽. 보내는 중이던 쪽만 바꾼다(다른 실행으로 옮겨진 쪽은 그대로).</summary>
    public void MarkUnknown(Guid runId, Guid pageId, string error)
    {
        using var c = db.Open();
        Run(c, null, "UPDATE ocr_run_pages SET state = 'Unknown', error = $e, next_attempt_at = NULL, finished_at = $now WHERE run_id = $r AND page_id = $p AND state IN ('Sending', 'Pending', 'Waiting')",
            ("$e", error), ("$now", Now()), ("$r", runId.ToString()), ("$p", pageId.ToString()));
    }

    /// <summary>속도 제한 뒤 다음 시도 시각과 누적 재시도 횟수를 남긴다.</summary>
    public void MarkWaiting(Guid runId, Guid pageId, int retries, DateTime nextAttemptAt, string error)
        => SetPage(runId, pageId, "state = 'Waiting', retries = $n, next_attempt_at = $at, error = $e",
            [("$n", retries), ("$at", FormatTime(nextAttemptAt)), ("$e", error)]);

    /// <summary>일시정지·Paused 상태에서 아직 보내지 않은 쪽(속도 제한 대기 포함)은 그대로 Pending/Waiting으로 남는다.</summary>
    public void SetRunStatus(Guid runId, OcrRunStatus status, string? reason)
    {
        using var c = db.Open();
        Run(c, null, "UPDATE ocr_runs SET status = $s, pause_reason = $r, updated_at = $now WHERE id = $id",
            ("$s", status.ToString()), ("$r", reason), ("$now", Now()), ("$id", runId.ToString()));
    }

    /// <summary>
    /// 앱 시작 때 부른다. 보내던 쪽(Sending)은 결과 미확인으로, 진행 중이던 실행은 일시정지로 바꾼다. 바꾼 쪽 수를 돌려준다.
    /// </summary>
    public int RecoverInterrupted()
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var now = Now();
        var pages = Run(c, tx, "UPDATE ocr_run_pages SET state = 'Unknown', error = $e, finished_at = $now WHERE state = 'Sending'",
            ("$e", "앱이 종료될 때 응답을 기다리고 있었습니다. 사용량이 이미 들었을 수 있습니다."), ("$now", now));
        Run(c, tx, "UPDATE ocr_runs SET status = 'Paused', pause_reason = $r, updated_at = $now WHERE status = 'Running'",
            ("$r", InterruptedReason), ("$now", now));
        tx.Commit();
        return pages;
    }

    /// <summary>교사가 고른 결과 미확인·실패 쪽만 다시 보낼 차례로 되돌린다. 되돌린 쪽 수를 돌려준다.</summary>
    public int ResetForRetry(Guid runId, IReadOnlyCollection<Guid> pageIds)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var n = 0;
        foreach (var id in pageIds)
            n += Run(c, tx, """
                UPDATE ocr_run_pages SET state = 'Pending', retries = 0, next_attempt_at = NULL, error = NULL
                WHERE run_id = $r AND page_id = $p AND state IN ('Unknown', 'Failed')
                """, ("$r", runId.ToString()), ("$p", id.ToString()));
        if (n > 0)
            Run(c, tx, "UPDATE ocr_runs SET status = CASE WHEN status = 'Completed' THEN 'Paused' ELSE status END, updated_at = $now WHERE id = $r",
                ("$r", runId.ToString()), ("$now", Now()));
        tx.Commit();
        return n;
    }

    /// <summary>쪽별 가장 최근 성공 결과.</summary>
    public IReadOnlyDictionary<Guid, PageOcrResult> LatestResults(Guid assignmentId)
    {
        using var c = db.Open();
        using var cmd = Command(c, null, """
            SELECT p.page_id, p.run_id, r.engine, r.model, r.effort, p.result_json, p.actual_model, p.input_tokens, p.output_tokens, p.finished_at
            FROM ocr_run_pages p JOIN ocr_runs r ON r.id = p.run_id
            WHERE r.assignment_id = $a AND p.state = 'Done'
            ORDER BY p.finished_at
            """, ("$a", assignmentId.ToString()));
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<Guid, PageOcrResult>();
        while (r.Read())
        {
            var result = OcrSchema.TryParse(r.GetString(5));
            if (result is null) continue;
            var page = Guid.Parse(r.GetString(0));
            map[page] = new PageOcrResult(page, Guid.Parse(r.GetString(1)),
                new OcrRunSettings(Enum.Parse<EngineKind>(r.GetString(2)), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)),
                result,
                new OcrUsage(r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetInt64(7), r.IsDBNull(8) ? null : r.GetInt64(8)),
                ParseTime(r.GetString(9)));
        }
        return map;
    }

    private void SetPage(Guid runId, Guid pageId, string set, (string, object?)[] args)
    {
        using var c = db.Open();
        var n = Run(c, null, $"UPDATE ocr_run_pages SET {set} WHERE run_id = $r AND page_id = $p",
            [.. args, ("$r", runId.ToString()), ("$p", pageId.ToString()), ("$now", Now())]);
        if (n == 0) throw new InvalidOperationException("실행에 없는 쪽입니다.");
    }

    private static string FormatTime(DateTime t) => t.ToString("O", CultureInfo.InvariantCulture);

    private static DateTime ParseTime(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
