using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Matching;
using Songeul.Core.Ocr;
using Songeul.Core.Roster;
using Songeul.Core.Submissions;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Scans;

namespace Songeul.Infrastructure.Tests.Storage;

public sealed class ArchiveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-arch-{Guid.NewGuid():N}");
    private readonly Database _db;
    private readonly AssignmentRepository _assignments;
    private readonly LinkRepository _links;
    private readonly OcrRepository _ocr;
    private readonly ReviewRepository _reviews;
    private readonly SubmissionOverview _overview;
    private readonly Assignment _a;
    private readonly AssignmentPaths _paths;
    private readonly List<RosterEntry> _students;
    private readonly List<string> _sources = [];
    private static readonly Term T = new(2026, 1);

    public ArchiveTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new Database(Path.Combine(_dir, "app.db"));
        _db.Migrate();
        var roster = new RosterRepository(_db);
        roster.AddTerm(T);
        IncomingRosterRow Row(string sn, string name) => new(new ValidRosterRow(2, sn, name, null, null, null, "2-2", false), "2-2");
        roster.Apply(T, RosterDiff.Compute([], [Row("0201", "가상가"), Row("0202", "가상나"), Row("0203", "가상다")]), RosterApplyOptions.None);
        _students = roster.Load(T).OrderBy(s => s.StudentNumber).ToList();
        _assignments = new AssignmentRepository(_db);
        _a = new Assignment(Guid.NewGuid(), T, "IV-1 원소", new DateOnly(2026, 5, 1), ["2-2"], new AssignmentSettings(1, null, []));
        _assignments.Create(_a, _students.Select(s => s.StudentId).ToList());
        _paths = AssignmentFolders.For(Path.Combine(_dir, "work"), _a);
        for (var i = 1; i <= 3; i++)
        {
            var src = Path.Combine(_dir, "src", $"scan{i}.jpg");
            TestFiles.Jpg(src);
            _sources.Add(src);
        }
        new ScanImporter(_assignments).Import(_a, _paths, _sources);
        _links = new LinkRepository(_db);
        _ocr = new OcrRepository(_db);
        _reviews = new ReviewRepository(_db);
        _overview = new SubmissionOverview(_assignments, _links, _ocr, roster, _reviews);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private IReadOnlyList<Core.Scans.ScanPage> Pages => _assignments.Pages(_a.Id);

    private void Done(params int[] pageIndexes)
    {
        var run = _ocr.CreateRun(_a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), pageIndexes.Select(i => Pages[i].Id).ToList());
        foreach (var i in pageIndexes)
        {
            _ocr.MarkSending(run.Id, Pages[i].Id);
            _ocr.SaveSuccess(run.Id, Pages[i].Id, new OcrPageResult($"전문{i}", [new OcrItem("1", $"답{i}", false)]), new OcrUsage(null, null, null));
        }
    }

    private ArchiveReport Archive()
    {
        var infos = _overview.Load(_a);
        return new FileArchiver(_db).Execute(SubmissionOverview.PlanArchive(_a, _paths, infos));
    }

    [Fact]
    public void Linked_and_ocr_done_goes_to_done_with_student_name_others_by_reason()
    {
        _links.Confirm(_a.Id, Pages[0].Id, _students[0].StudentId);
        Done(0);
        _links.Confirm(_a.Id, Pages[1].Id, null); // 분류안됨
        // Pages[2]: 인식 전 → 처리전 그대로

        var report = Archive();

        Assert.Equal(2, report.Moved);
        Assert.Equal(Path.Combine(_paths.Done, "0201_가상가_IV-1 원소.jpg"), Pages[0].WorkingPath);
        Assert.True(File.Exists(Pages[0].WorkingPath));
        Assert.StartsWith(_paths.Unsorted, Pages[1].WorkingPath);
        Assert.StartsWith(_paths.Pending, Pages[2].WorkingPath);
        Assert.All(_sources, s => Assert.True(File.Exists(s)));
        Assert.Empty(SubmissionOverview.PlanArchive(_a, _paths, _overview.Load(_a))); // 다시 하면 할 일 없음
    }

    [Fact]
    public void Same_name_keeps_both_with_counter()
    {
        _links.Confirm(_a.Id, Pages[0].Id, _students[0].StudentId);
        _links.Confirm(_a.Id, Pages[1].Id, _students[0].StudentId); // 재스캔: 같은 학생
        Done(0, 1);
        Archive();
        var names = Pages.Take(2).Select(p => Path.GetFileName(p.WorkingPath)).Order().ToList();
        Assert.Equal(["0201_가상가_IV-1 원소(2).jpg", "0201_가상가_IV-1 원소.jpg"], names.Order(StringComparer.Ordinal));
        var infos = _overview.Load(_a);
        Assert.Equal([SubmissionRole.Previous, SubmissionRole.Current], infos.Take(2).Select(i => i.Verdict.Role));
    }

    [Fact]
    public void Correction_moves_file_back_out_of_done()
    {
        _links.Confirm(_a.Id, Pages[0].Id, _students[0].StudentId);
        Done(0);
        Archive();
        Assert.StartsWith(_paths.Done, Pages[0].WorkingPath);

        _links.ApplyBatch(_a.Id, [(Pages[0].Id, null)], []);
        Archive();
        Assert.StartsWith(_paths.Unsorted, Pages[0].WorkingPath);
        Assert.Equal(FileArchiver.WorkingStem(Pages[0]), Path.GetFileNameWithoutExtension(Pages[0].WorkingPath));
    }

    [Fact]
    public void Interrupted_move_is_recovered_on_restart()
    {
        _links.Confirm(_a.Id, Pages[0].Id, _students[0].StudentId);
        _links.Confirm(_a.Id, Pages[1].Id, _students[1].StudentId);
        Done(0, 1);
        var plan = SubmissionOverview.PlanArchive(_a, _paths, _overview.Load(_a));
        Assert.Equal(2, plan.Count);

        // 기록만 하고 첫 파일은 옮긴 뒤, 둘째는 옮기기 전에 앱이 꺼진 상황
        using (var c = _db.Open())
            foreach (var m in plan)
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO file_moves (page_id, from_path, to_path, state, sha, created_at) VALUES ($p, $f, $t, 'Planned', $sha, 'x')";
                cmd.Parameters.AddWithValue("$sha", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(m.From))));
                cmd.Parameters.AddWithValue("$p", m.PageId.ToString());
                cmd.Parameters.AddWithValue("$f", m.From);
                cmd.Parameters.AddWithValue("$t", m.To);
                cmd.ExecuteNonQuery();
            }
        Directory.CreateDirectory(_paths.Done);
        File.Move(plan[0].From, plan[0].To);

        var report = new FileArchiver(_db).Recover();

        Assert.Equal(2, report.Moved);
        Assert.Equal(plan[0].To, Pages.Single(p => p.Id == plan[0].PageId).WorkingPath);
        Assert.Equal(plan[1].To, Pages.Single(p => p.Id == plan[1].PageId).WorkingPath);
        Assert.True(File.Exists(plan[1].To));
        Assert.Equal(0, new FileArchiver(_db).Recover().Moved);
    }

    [Fact]
    public void Final_answers_prefer_teacher_edits()
    {
        _links.Confirm(_a.Id, Pages[0].Id, _students[0].StudentId);
        Done(0);
        _reviews.Save(Pages[0].Id, "1", "고친 답");
        _reviews.Save(Pages[0].Id, ReviewRepository.FullTextLabel, "고친 전문");
        var info = _overview.Load(_a)[0];
        Assert.Equal("고친 답", info.FinalAnswers()["1"]);
        Assert.Equal("고친 전문", info.FinalFullText());
        _reviews.Save(Pages[0].Id, "1", null);
        Assert.Equal("답0", _overview.Load(_a)[0].FinalAnswers()["1"]);
    }

    [Fact]
    public void Ocr_problem_sends_to_unsorted()
    {
        _links.Confirm(_a.Id, Pages[0].Id, _students[0].StudentId);
        var run = _ocr.CreateRun(_a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), [Pages[0].Id]);
        _ocr.MarkUnknown(run.Id, Pages[0].Id, "timeout");
        var v = _overview.Load(_a)[0].Verdict;
        Assert.Equal((ArchiveFolder.Unsorted, CurrentSubmission.OcrProblem), (v.Folder, v.Reason));
    }

    [Fact]
    public void Attached_page_joins_submission()
    {
        var two = _a with { Settings = new AssignmentSettings(2, null, []) };
        _assignments.Update(two);
        _assignments.SetStartsSubmission(Pages[1].Id, true);
        _assignments.SetAttachedTo(Pages[2].Id, Pages[0].Id);
        var groups = Core.Scans.PageGrouper.Group(Pages, 2);
        Assert.Equal(2, groups[0].Pages.Count);
        Assert.Equal(Pages[2].Id, groups[0].Pages[1].Id);
    }

    [Fact]
    public void Recovery_refuses_destination_with_other_content()
    {
        _links.Confirm(_a.Id, Pages[0].Id, _students[0].StudentId);
        Done(0);
        var m = Assert.Single(SubmissionOverview.PlanArchive(_a, _paths, _overview.Load(_a)));
        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO file_moves (page_id, from_path, to_path, state, sha, created_at) VALUES ($p, $f, $t, 'Planned', $sha, 'x')";
            cmd.Parameters.AddWithValue("$p", m.PageId.ToString());
            cmd.Parameters.AddWithValue("$f", m.From);
            cmd.Parameters.AddWithValue("$t", m.To);
            cmd.Parameters.AddWithValue("$sha", "DIFFERENT");
            cmd.ExecuteNonQuery();
        }
        Directory.CreateDirectory(_paths.Done);
        File.Move(m.From, m.To);
        var report = new FileArchiver(_db).Recover();
        Assert.Equal(0, report.Moved);
        Assert.Single(report.Problems);
        Assert.Equal(m.From, Pages[0].WorkingPath);
    }
}
