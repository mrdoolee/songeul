using Songeul.Core.Domain;
using Songeul.Core.Roster;

namespace Songeul.Core.Tests.Roster;

public class RosterDiffTests
{
    private static readonly Term T = new(2026, 1);

    private static RosterEntry Entry(string sn, string name, string label = "2-2", DateOnly? withdrawn = null)
        => new(Guid.NewGuid(), T, sn, name, 2, 2, int.Parse(sn[^2..]), label, null, withdrawn);

    private static IncomingRosterRow In(string sn, string name, string label = "2-2")
        => new(new ValidRosterRow(2, sn, name, 2, 2, int.Parse(sn[^2..]), null, false), label);

    [Fact]
    public void New_number_is_added()
    {
        var diff = RosterDiff.Compute([Entry("2201", "가")], [In("2201", "가"), In("2202", "나")]);
        Assert.Equal("2202", Assert.Single(diff.Added).Row.StudentNumber);
        Assert.Single(diff.Unchanged);
        Assert.Empty(diff.Changed);
        Assert.Empty(diff.Missing);
    }

    [Fact]
    public void Missing_number_is_reported_not_deleted()
    {
        var gone = Entry("2203", "다");
        var diff = RosterDiff.Compute([Entry("2201", "가"), gone], [In("2201", "가")]);
        Assert.Same(gone, Assert.Single(diff.Missing));
        Assert.Empty(diff.Added);
    }

    [Fact]
    public void Name_change_is_changed_and_keeps_student_id()
    {
        var existing = Entry("2201", "가");
        var diff = RosterDiff.Compute([existing], [In("2201", "가나")]);
        var change = Assert.Single(diff.Changed);
        Assert.Equal(existing.StudentId, change.Existing.StudentId);
        Assert.Equal("가나", change.Incoming.Row.Name);
    }

    [Fact]
    public void Class_label_change_is_changed()
    {
        var diff = RosterDiff.Compute([Entry("2201", "가", "2-2")], [In("2201", "가", "2-3")]);
        Assert.Single(diff.Changed);
    }

    [Fact]
    public void Id_only_reimport_keeps_grade_class_number()
    {
        var existing = Entry("2201", "가");
        var idOnly = new IncomingRosterRow(new ValidRosterRow(2, "2201", "가", null, null, null, "2-2", false), "2-2");

        var diff = RosterDiff.Compute([existing], [idOnly]);

        var same = Assert.Single(diff.Unchanged);
        Assert.Equal((2, 2, 1), (same.Incoming.Row.Grade, same.Incoming.Row.ClassNo, same.Incoming.Row.Number));
        Assert.Empty(diff.Changed);
    }

    [Fact]
    public void Id_only_reimport_with_new_class_drops_old_grade_class_number()
    {
        var idOnly = new IncomingRosterRow(new ValidRosterRow(2, "2201", "가", null, null, null, "과학반", false), "과학반");
        var change = Assert.Single(RosterDiff.Compute([Entry("2201", "가")], [idOnly]).Changed);
        Assert.Null(change.Incoming.Row.ClassNo);
    }

    [Fact]
    public void Renumber_pairs_missing_and_added()
    {
        var existing = Entry("2201", "가");
        var diff = RosterDiff.Compute([existing], [In("2209", "가")]);
        Assert.Single(diff.Added);
        Assert.Single(diff.Missing);

        var paired = diff.Renumber(existing, diff.Added[0]);

        Assert.Empty(paired.Added);
        Assert.Empty(paired.Missing);
        var change = Assert.Single(paired.Changed);
        Assert.Equal(existing.StudentId, change.Existing.StudentId);
        Assert.Equal("2209", change.Incoming.Row.StudentNumber);
    }

    [Fact]
    public void Renumber_rejects_rows_not_in_diff()
    {
        var existing = Entry("2201", "가");
        var diff = RosterDiff.Compute([existing], [In("2201", "가")]);
        Assert.Throws<ArgumentException>(() => diff.Renumber(existing, In("2209", "가")));
    }

    [Fact]
    public void Withdrawn_student_back_in_list_is_reenrolled()
    {
        var diff = RosterDiff.Compute([Entry("2201", "가", withdrawn: new DateOnly(2026, 5, 1))], [In("2201", "가")]);
        Assert.True(Assert.Single(diff.Changed).IsReenrollment);
    }

    [Fact]
    public void Withdrawn_student_not_reported_missing_again()
    {
        var diff = RosterDiff.Compute([Entry("2201", "가", withdrawn: new DateOnly(2026, 5, 1))], []);
        Assert.Empty(diff.Missing);
    }

    [Fact]
    public void Withdrawn_student_back_in_list_is_changed()
    {
        var diff = RosterDiff.Compute([Entry("2201", "가", withdrawn: new DateOnly(2026, 5, 1))], [In("2201", "가")]);
        Assert.Single(diff.Changed);
    }
}
