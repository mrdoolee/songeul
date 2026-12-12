using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Matching;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Tests.Storage;

public sealed class LinkRepositoryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"songeul-link-{Guid.NewGuid():N}.db");
    private readonly LinkRepository _links;
    private readonly Database _db;
    private readonly Guid _a = Guid.NewGuid();
    private int _nextNumber = 2201;

    public LinkRepositoryTests()
    {
        var db = new Database(_path);
        db.Migrate();
        _db = db;
        new RosterRepository(db).AddTerm(new Term(2026, 1));
        new AssignmentRepository(db).Create(new Assignment(_a, new Term(2026, 1), "과제", new DateOnly(2026, 5, 1), ["2-2"], new AssignmentSettings(1, null, [])), []);
        _links = new LinkRepository(db);
    }

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    [Fact]
    public void Upsert_and_list_round_trip()
    {
        var link = new SubmissionLink(_a, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), LinkStatus.Auto, "{\"x\":1}", "메모");
        _links.Upsert(link);
        Assert.Equal(link, Assert.Single(_links.List(_a)));

        _links.Upsert(link with { Status = LinkStatus.NeedsReview, StudentId = null });
        Assert.Equal(LinkStatus.NeedsReview, Assert.Single(_links.List(_a)).Status);
    }

    [Fact]
    public void Auto_applied_round_trips_and_survives_confirm()
    {
        Guid page = Guid.NewGuid(), auto = Guid.NewGuid();
        _links.Upsert(new SubmissionLink(_a, page, auto, auto, LinkStatus.Auto, "{}", null, AutoApplied: true));
        _links.Confirm(_a, page, Student());
        Assert.True(Assert.Single(_links.List(_a)).AutoApplied);
    }

    [Theory]
    [InlineData(LinkStatus.Confirmed)]
    [InlineData(LinkStatus.Unresolved)]
    public void Recognition_upsert_does_not_overwrite_teacher_decision(LinkStatus decided)
    {
        var page = Guid.NewGuid();
        var chosen = Student();
        _links.Upsert(new SubmissionLink(_a, page, null, null, LinkStatus.NeedsReview, "{}", null));
        _links.Confirm(_a, page, decided == LinkStatus.Confirmed ? chosen : null);

        var written = _links.UpsertRecognition(new SubmissionLink(_a, page, Guid.NewGuid(), Guid.NewGuid(), LinkStatus.Auto, "{\"new\":1}", null, true));

        Assert.False(written);
        var link = Assert.Single(_links.List(_a));
        Assert.Equal(decided, link.Status);
        Assert.Equal(decided == LinkStatus.Confirmed ? chosen : null, link.StudentId);
    }

    [Fact]
    public void Recognition_upsert_writes_undecided_rows()
    {
        var page = Guid.NewGuid();
        Assert.True(_links.UpsertRecognition(new SubmissionLink(_a, page, null, null, LinkStatus.NeedsReview, "{}", null)));
        Assert.True(_links.UpsertRecognition(new SubmissionLink(_a, page, Student(), null, LinkStatus.Auto, "{}", null, true)));
        Assert.Equal(LinkStatus.Auto, Assert.Single(_links.List(_a)).Status);
    }

    [Fact]
    public void Confirm_sets_status_and_keeps_auto()
    {
        Guid page = Guid.NewGuid(), auto = Guid.NewGuid(), chosen = Student();
        _links.Upsert(new SubmissionLink(_a, page, auto, auto, LinkStatus.Auto, "{}", null));

        _links.Confirm(_a, page, chosen);

        var link = Assert.Single(_links.List(_a));
        Assert.Equal((chosen, auto, LinkStatus.Confirmed), (link.StudentId, link.AutoStudentId, link.Status));
    }

    [Fact]
    public void Confirm_null_marks_unresolved()
    {
        var page = Guid.NewGuid();
        _links.Upsert(new SubmissionLink(_a, page, null, null, LinkStatus.NeedsReview, "{}", null));
        _links.Confirm(_a, page, null);
        Assert.Equal(LinkStatus.Unresolved, Assert.Single(_links.List(_a)).Status);
    }

    [Fact]
    public void Confirm_without_existing_row_creates_it()
    {
        var page = Guid.NewGuid();
        var student = Student();
        _links.Confirm(_a, page, student);
        Assert.Equal(student, Assert.Single(_links.List(_a)).StudentId);
    }

    /// <summary>과제 학기(2026-1) 명단에 넣은 가상 학생.</summary>
    private Guid Student()
    {
        var id = Guid.NewGuid();
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO students (id) VALUES ($id);
            INSERT INTO roster_entries (student_id, school_year, semester, student_number, name, class_label)
            VALUES ($id, 2026, 1, $sn, '가상', '2-2');
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$sn", (_nextNumber++).ToString(System.Globalization.CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
        return id;
    }

    [Fact]
    public void Students_off_the_roster_are_never_linked()
    {
        var page = Guid.NewGuid();
        var gone = Guid.NewGuid();   // 명단에 없는(그사이 지운) 학생
        var kept = Student();

        Assert.True(_links.UpsertRecognition(new SubmissionLink(_a, page, gone, gone, LinkStatus.Auto, "{}", null, true)));
        var link = Assert.Single(_links.List(_a));
        Assert.Equal((LinkStatus.NeedsReview, (Guid?)null, (Guid?)null, false), (link.Status, link.StudentId, link.AutoStudentId, link.AutoApplied));

        Assert.Throws<StudentNotOnRosterException>(() => _links.Confirm(_a, page, gone));
        Assert.Throws<StudentNotOnRosterException>(() => _links.ApplyBatch(_a, [(page, kept)], [(gone, page)]));
        Assert.Null(Assert.Single(_links.List(_a)).StudentId);   // 정정 목록은 하나도 쓰지 않았다
        Assert.Empty(_links.Designations(_a));
    }
}
