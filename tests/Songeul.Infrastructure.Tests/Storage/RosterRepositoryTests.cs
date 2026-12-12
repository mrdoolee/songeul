using Songeul.Core.Domain;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Tests.Storage;

public sealed class RosterRepositoryTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"songeul-test-{Guid.NewGuid():N}.db");
    private readonly Database _db;
    private readonly RosterRepository _repo;
    private static readonly Term T1 = new(2026, 1);
    private static readonly Term T2 = new(2026, 2);

    public RosterRepositoryTests()
    {
        _db = new Database(_path);
        _db.Migrate();
        _repo = new RosterRepository(_db);
    }

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private static IncomingRosterRow In(string sn, string name, string label = "1-1", int? g = null, int? c = null, int? n = null)
        => new(new ValidRosterRow(2, sn, name, g, c, n, null, false), label);

    private void Import(Term term, params IncomingRosterRow[] rows)
        => _repo.Apply(term, RosterDiff.Compute(_repo.Load(term), rows), RosterApplyOptions.None);

    [Fact]
    public void Apply_then_load_preserves_leading_zero()
    {
        _repo.AddTerm(T1);
        Import(T1, In("0107", "가상학생1"), In("01008", "가상학생2", "1-10"));

        var entries = _repo.Load(T1);

        Assert.Equal(["0107", "01008"], entries.Select(e => e.StudentNumber).Order(StringComparer.Ordinal).Reverse());
        Assert.All(entries, e => Assert.Equal(T1, e.Term));
    }

    [Fact]
    public void Grade_class_number_round_trip()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가상학생", "2-2", 2, 2, 1));

        var e = Assert.Single(_repo.Load(T1));
        Assert.Equal((2, 2, 1, "2-2"), (e.Grade, e.ClassNo, e.Number, e.ClassLabel));
        Assert.Null(e.WithdrawnOn);
    }

    [Fact]
    public void Missing_student_withdrawn_only_when_selected()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가"), In("2202", "나"), In("2203", "다"));
        var before = _repo.Load(T1);
        var withdraw = before.Single(e => e.StudentNumber == "2202").StudentId;

        var diff = RosterDiff.Compute(before, [In("2201", "가")]);
        _repo.Apply(T1, diff, new RosterApplyOptions(new HashSet<Guid> { withdraw }, new DateOnly(2026, 5, 1), null));

        var after = _repo.Load(T1).ToDictionary(e => e.StudentNumber);
        Assert.Equal(3, after.Count);
        Assert.Equal(new DateOnly(2026, 5, 1), after["2202"].WithdrawnOn);
        Assert.Null(after["2203"].WithdrawnOn);
    }

    [Fact]
    public void Changed_row_keeps_student_id()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가"));
        var id = Assert.Single(_repo.Load(T1)).StudentId;

        Import(T1, In("2201", "가나", "2-9"));

        var e = Assert.Single(_repo.Load(T1));
        Assert.Equal(id, e.StudentId);
        Assert.Equal(("가나", "2-9"), (e.Name, e.ClassLabel));
    }

    [Fact]
    public void Terms_are_isolated()
    {
        _repo.AddTerm(T1);
        _repo.AddTerm(T2);
        Import(T1, In("2201", "가"));

        Assert.Empty(_repo.Load(T2));
        Assert.Equal([T2, T1], _repo.ListTerms());
    }

    [Fact]
    public void Migrate_is_idempotent()
    {
        _repo.AddTerm(T1);
        _db.Migrate();
        Assert.Equal([T1], _repo.ListTerms());
    }

    [Fact]
    public void Renumber_keeps_student_id()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가"));
        var before = Assert.Single(_repo.Load(T1));

        var diff = RosterDiff.Compute(_repo.Load(T1), [In("2209", "가")]);
        _repo.Apply(T1, diff.Renumber(diff.Missing[0], diff.Added[0]), RosterApplyOptions.None);

        var after = Assert.Single(_repo.Load(T1));
        Assert.Equal(before.StudentId, after.StudentId);
        Assert.Equal("2209", after.StudentNumber);
    }

    [Fact]
    public void Swapped_names_pair_by_number_as_name_changes()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가"), In("2202", "나"));
        var ids = _repo.Load(T1).ToDictionary(e => e.Name, e => e.StudentId);

        // 학번은 그대로 두고 이름만 맞바뀐 명단: 학번으로 짝지어 이름 변경 두 건이 되고 UNIQUE 충돌 없이 반영된다.
        Import(T1, In("2201", "나"), In("2202", "가"));

        var after = _repo.Load(T1).ToDictionary(e => e.StudentNumber);
        Assert.Equal("나", after["2201"].Name);
        Assert.Equal(ids["가"], after["2201"].StudentId);
    }

    [Fact]
    public void Added_on_reimport_records_enroll_date()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가"));
        Assert.Null(Assert.Single(_repo.Load(T1)).EnrolledOn);

        var diff = RosterDiff.Compute(_repo.Load(T1), [In("2201", "가"), In("2202", "나")]);
        _repo.Apply(T1, diff, RosterApplyOptions.None with { EnrollOn = new DateOnly(2026, 4, 1) });

        var added = _repo.Load(T1).Single(e => e.StudentNumber == "2202");
        Assert.Equal(new DateOnly(2026, 4, 1), added.EnrolledOn);
        var ev = Assert.Single(_repo.LoadEvents(T1, added.StudentId));
        Assert.Equal((RosterEventKind.Enrolled, new DateOnly(2026, 4, 1)), (ev.Kind, ev.EffectiveOn));
    }

    [Fact]
    public void Reenrollment_requires_date_and_keeps_withdrawal_history()
    {
        _repo.AddTerm(T1);
        Import(T1, In("0107", "가"));
        var id = Assert.Single(_repo.Load(T1)).StudentId;
        var gone = RosterDiff.Compute(_repo.Load(T1), []);
        _repo.Apply(T1, gone, new RosterApplyOptions(new HashSet<Guid> { id }, new DateOnly(2026, 5, 20), null));

        var back = RosterDiff.Compute(_repo.Load(T1), [In("0107", "가")]);
        Assert.Throws<ArgumentException>(() => _repo.Apply(T1, back, RosterApplyOptions.None));
        _repo.Apply(T1, back, RosterApplyOptions.None with { EnrollOn = new DateOnly(2026, 6, 10) });

        var e = Assert.Single(_repo.Load(T1));
        Assert.Null(e.WithdrawnOn);
        Assert.Equal(new DateOnly(2026, 6, 10), e.EnrolledOn);
        Assert.Equal(
            [(RosterEventKind.Withdrawn, new DateOnly(2026, 5, 20)), (RosterEventKind.Reenrolled, new DateOnly(2026, 6, 10))],
            _repo.LoadEvents(T1, id).Select(x => (x.Kind, x.EffectiveOn)));
    }

    [Fact]
    public void Load_all_events_groups_by_student()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가"), In("2202", "나"));
        var ids = _repo.Load(T1).ToDictionary(e => e.StudentNumber, e => e.StudentId);
        _repo.Apply(T1, RosterDiff.Compute(_repo.Load(T1), [In("2201", "가")]),
            new RosterApplyOptions(new HashSet<Guid> { ids["2202"] }, new DateOnly(2026, 5, 1), null));

        var all = _repo.LoadAllEvents(T1);

        Assert.False(all.ContainsKey(ids["2201"]));
        Assert.Equal(RosterEventKind.Withdrawn, Assert.Single(all[ids["2202"]]).Kind);
    }

    [Fact]
    public void Stale_diff_is_rejected()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가"));
        var snapshot = _repo.Load(T1);
        var a = RosterDiff.Compute(snapshot, [In("2201", "가나")]);
        var b = RosterDiff.Compute(snapshot, [In("2201", "가", "2-9")]);

        _repo.Apply(T1, a, RosterApplyOptions.None);
        Assert.Throws<RosterConflictException>(() => _repo.Apply(T1, b, RosterApplyOptions.None));
        Assert.Equal("가나", Assert.Single(_repo.Load(T1)).Name);
    }

    [Fact]
    public void Stale_add_is_rejected()
    {
        _repo.AddTerm(T1);
        var a = RosterDiff.Compute([], [In("2201", "가")]);
        var b = RosterDiff.Compute([], [In("2201", "나")]);
        _repo.Apply(T1, a, RosterApplyOptions.None);
        Assert.Throws<RosterConflictException>(() => _repo.Apply(T1, b, RosterApplyOptions.None));
    }

    [Fact]
    public void Apply_to_unknown_term_throws()
        => Assert.ThrowsAny<Exception>(() => Import(T2, In("2201", "가")));

    [Fact]
    public void Update_entry_changes_fields_and_keeps_the_student_id()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가상하나", "2-2", 2, 2, 1), In("2202", "가상둘", "2-2", 2, 2, 2));
        var before = _repo.Load(T1).Single(e => e.StudentNumber == "2201");

        _repo.UpdateEntry(before, before with { Name = "가상고침", StudentNumber = "2203", Number = 3 });

        var after = _repo.Load(T1).Single(e => e.StudentId == before.StudentId);
        Assert.Equal(("가상고침", "2203", 3), (after.Name, after.StudentNumber, after.Number));
        Assert.Throws<RosterConflictException>(() => _repo.UpdateEntry(before, before with { Name = "다시" }));   // 그사이 바뀜
        Assert.Throws<RosterConflictException>(() => _repo.UpdateEntry(after, after with { StudentNumber = "2202" }));   // 다른 학생 학번
    }

    [Fact]
    public void Delete_entry_removes_targets_but_refuses_linked_students()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가상하나", "2-2"), In("2202", "가상둘", "2-2"));
        var one = _repo.Load(T1).Single(e => e.StudentNumber == "2201");
        var two = _repo.Load(T1).Single(e => e.StudentNumber == "2202");
        var assignments = new AssignmentRepository(_db);
        var a = new Core.Assignments.Assignment(Guid.NewGuid(), T1, "과제", new DateOnly(2026, 5, 1), ["2-2"], new Core.Assignments.AssignmentSettings(1, null, []));
        assignments.Create(a, [one.StudentId, two.StudentId]);
        new LinkRepository(_db).Confirm(a.Id, Guid.NewGuid(), two.StudentId);

        Assert.Equal(1, _repo.TargetCount(one));
        Assert.Null(_repo.DeleteBlocker(one));
        _repo.DeleteEntry(one);
        Assert.DoesNotContain(_repo.Load(T1), e => e.StudentId == one.StudentId);
        Assert.Equal([two.StudentId], assignments.Targets(a.Id));

        Assert.Contains("연결", _repo.DeleteBlocker(two));
        Assert.Throws<InvalidOperationException>(() => _repo.DeleteEntry(two));
        Assert.Contains(_repo.Load(T1), e => e.StudentId == two.StudentId);
    }

    [Fact]
    public void Lookup_id_placeholders_do_not_block_deleting_but_issued_codes_do()
    {
        _repo.AddTerm(T1);
        Import(T1, In("2201", "가상하나", "2-2"), In("2202", "가상둘", "2-2"));
        var one = _repo.Load(T1).Single(e => e.StudentNumber == "2201");
        var two = _repo.Load(T1).Single(e => e.StudentNumber == "2202");
        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO lookup_codes (student_id, school_year, semester, public_id) VALUES ($a, 2026, 1, 'pub-a');
                INSERT INTO lookup_codes (student_id, school_year, semester, public_id, code_hash, issued_at) VALUES ($b, 2026, 1, 'pub-b', 'h', 'now');
                """;
            cmd.Parameters.AddWithValue("$a", one.StudentId.ToString());
            cmd.Parameters.AddWithValue("$b", two.StudentId.ToString());
            cmd.ExecuteNonQuery();
        }

        Assert.Null(_repo.DeleteBlocker(one));   // 현황 전송 때 만든 공개 ID 자리뿐
        _repo.DeleteEntry(one);
        Assert.Contains("조회 코드", _repo.DeleteBlocker(two));
        using var check = _db.Open();
        using var count = check.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM lookup_codes WHERE student_id = $a";
        count.Parameters.AddWithValue("$a", one.StudentId.ToString());
        Assert.Equal(0L, (long)count.ExecuteScalar()!);
    }
}
