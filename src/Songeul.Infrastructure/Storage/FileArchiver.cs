using System.Globalization;
using System.Text.RegularExpressions;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Scans;
using Songeul.Core.Submissions;
using static Songeul.Infrastructure.Storage.SqlHelpers;

namespace Songeul.Infrastructure.Storage;

public sealed record PlannedMove(Guid PageId, string From, string To);

public sealed record ArchiveReport(int Moved, IReadOnlyList<string> Problems);

/// <summary>
/// 제출 건의 작업 사본을 처리전·처리됨·분류안됨으로 옮긴다. 원본은 건드리지 않는다.
/// 옮기기 전에 쪽 id와 출발·목적 경로를 기록하고, 옮긴 뒤 쪽의 작업 사본 경로를 함께 갱신한다.
/// 앱이 중간에 꺼지면 Recover가 남은 이동만 마무리한다. 같은 이름이 있으면 (2), (3)을 붙여 덮어쓰지 않는다.
/// </summary>
public sealed partial class FileArchiver(Database db)
{
    /// <summary>가져올 때 붙인 작업 사본 이름(처리전·분류안됨에서 쓰는 이름).</summary>
    public static string WorkingStem(ScanPage p)
        => $"{p.Sequence.ToString("0000", CultureInfo.InvariantCulture)}_{Path.GetFileNameWithoutExtension(p.SourcePath)}"
           + (p.SourcePageIndex is int i ? $"_p{(i + 1).ToString("000", CultureInfo.InvariantCulture)}" : "");

    /// <summary>처리됨 이름: 학번_이름_과제명[_p쪽].</summary>
    public static string DoneStem(RosterEntry student, Assignment a, int pageNumber, int pageCount)
        => AssignmentFolders.SafeName($"{student.StudentNumber}_{student.Name}_{a.Name}" + (pageCount > 1 ? $"_p{pageNumber}" : ""));

    public static IReadOnlyList<PlannedMove> Plan(Assignment a, AssignmentPaths paths, IReadOnlyList<SubmissionGroup> groups,
        IReadOnlyDictionary<Guid, SubmissionVerdict> verdicts, IReadOnlyDictionary<Guid, RosterEntry> studentsByFirstPage)
    {
        var moves = new List<PlannedMove>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in groups)
        {
            if (!verdicts.TryGetValue(g.Key, out var v)) continue;
            var dir = v.Folder switch { ArchiveFolder.Done => paths.Done, ArchiveFolder.Unsorted => paths.Unsorted, _ => paths.Pending };
            for (var i = 0; i < g.Pages.Count; i++)
            {
                var page = g.Pages[i];
                var stem = v.Folder == ArchiveFolder.Done && studentsByFirstPage.TryGetValue(g.Key, out var s)
                    ? DoneStem(s, a, i + 1, g.Pages.Count)
                    : WorkingStem(page);
                var ext = Path.GetExtension(page.WorkingPath);
                var currentDir = Path.GetDirectoryName(Path.GetFullPath(page.WorkingPath));
                if (string.Equals(currentDir, Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)
                    && string.Equals(StripCounter(Path.GetFileNameWithoutExtension(page.WorkingPath)), stem, StringComparison.OrdinalIgnoreCase))
                {
                    taken.Add(Path.GetFullPath(page.WorkingPath));
                    continue;
                }
                var target = Unique(dir, stem, ext, taken);
                taken.Add(target);
                moves.Add(new PlannedMove(page.Id, page.WorkingPath, target));
            }
        }
        return moves;
    }

    private static string StripCounter(string stem) => CounterRegex().Replace(stem, "");

    [GeneratedRegex(@"\(\d+\)$")]
    private static partial Regex CounterRegex();

    private static string Unique(string dir, string stem, string ext, HashSet<string> taken)
    {
        var path = Path.GetFullPath(Path.Combine(dir, stem + ext));
        for (var n = 2; File.Exists(path) || taken.Contains(path); n++)
            path = Path.GetFullPath(Path.Combine(dir, $"{stem}({n}){ext}"));
        return path;
    }

    /// <summary>이동을 기록한 뒤 하나씩 옮긴다. 실패한 쪽은 이유를 남기고 다음으로 넘어간다.</summary>
    public ArchiveReport Execute(IReadOnlyList<PlannedMove> moves)
    {
        if (moves.Count == 0) return new ArchiveReport(0, []);
        var ids = new List<long>();
        var hashes = moves.Select(m => Sha(m.From)).ToList();
        using (var c = db.Open())
        using (var tx = c.BeginTransaction())
        {
            foreach (var m in moves)
            {
                Run(c, tx, "INSERT INTO file_moves (page_id, from_path, to_path, state, sha, created_at) VALUES ($p, $f, $t, 'Planned', $sha, $now)",
                    ("$p", m.PageId.ToString()), ("$f", m.From), ("$t", m.To), ("$sha", hashes[ids.Count]), ("$now", Now()));
                using var last = Command(c, tx, "SELECT last_insert_rowid()");
                ids.Add((long)last.ExecuteScalar()!);
            }
            tx.Commit();
        }
        var moved = 0;
        var problems = new List<string>();
        for (var i = 0; i < moves.Count; i++)
        {
            var error = Complete(ids[i], moves[i].PageId, moves[i].From, moves[i].To, hashes[i]);
            if (error is null) moved++;
            else problems.Add(error);
        }
        return new ArchiveReport(moved, problems);
    }

    /// <summary>앱 시작 때: 기록만 남고 끝나지 않은 이동을 마무리한다.</summary>
    public ArchiveReport Recover()
    {
        var pending = new List<(long Id, Guid Page, string From, string To, string? Sha)>();
        using (var c = db.Open())
        using (var cmd = Command(c, null, "SELECT id, page_id, from_path, to_path, sha FROM file_moves WHERE state = 'Planned' ORDER BY id"))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) pending.Add((r.GetInt64(0), Guid.Parse(r.GetString(1)), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)));
        var moved = 0;
        var problems = new List<string>();
        foreach (var (id, page, from, to, sha) in pending)
        {
            var error = Complete(id, page, from, to, sha);
            if (error is null) moved++;
            else problems.Add(error);
        }
        return new ArchiveReport(moved, problems);
    }

    private static string? Sha(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Retarget(long id, string to)
    {
        using var c = db.Open();
        Run(c, null, "UPDATE file_moves SET to_path = $t WHERE id = $id", ("$t", to), ("$id", id));
    }

    private string? Complete(long id, Guid pageId, string from, string to, string? expectedSha)
    {
        try
        {
            if (expectedSha is null)
            {
                Finish(id, pageId, null, "옮길 파일 내용을 확인할 수 없습니다: " + from);
                return $"{Path.GetFileName(from)}: 파일 내용을 확인할 수 없습니다.";
            }
            if (File.Exists(from))
            {
                if (Sha(from) != expectedSha)
                {
                    Finish(id, pageId, null, "옮기려던 파일 내용이 바뀌었습니다: " + from);
                    return $"{Path.GetFileName(from)}: 파일 내용이 바뀌어 옮기지 않았습니다.";
                }
                if (File.Exists(to))
                {
                    // 목적 이름이 그사이 쓰였으면 새 이름을 먼저 기록한 뒤 옮긴다.
                    var dir = Path.GetDirectoryName(to)!;
                    to = Unique(dir, Path.GetFileNameWithoutExtension(to), Path.GetExtension(to), []);
                    Retarget(id, to);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Move(from, to, overwrite: false);
            }
            else if (!File.Exists(to))
            {
                Finish(id, pageId, null, "옮길 파일을 찾을 수 없습니다: " + from);
                return $"{Path.GetFileName(from)}: 파일을 찾을 수 없습니다.";
            }
            else if (Sha(to) != expectedSha)
            {
                // 목적 파일이 이 쪽의 사본이 아니다(다른 학생 파일일 수 있음).
                Finish(id, pageId, null, "옮긴 파일을 확인할 수 없습니다: " + to);
                return $"{Path.GetFileName(from)}: 옮긴 파일을 확인할 수 없습니다.";
            }
            Finish(id, pageId, to, null);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Finish(id, pageId, null, ex.Message);
            return $"{Path.GetFileName(from)}: {ex.Message}";
        }
    }

    private void Finish(long id, Guid pageId, string? newPath, string? error)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        if (newPath is not null)
        {
            Run(c, tx, "UPDATE scan_pages SET working_path = $w WHERE id = $p", ("$w", newPath), ("$p", pageId.ToString()));
            Run(c, tx, "UPDATE file_moves SET state = 'Done', to_path = $t WHERE id = $id", ("$t", newPath), ("$id", id));
        }
        else
            Run(c, tx, "UPDATE file_moves SET state = 'Failed', error = $e WHERE id = $id", ("$e", error), ("$id", id));
        tx.Commit();
    }
}
