using Songeul.Core.Domain;
using Songeul.Core.Matching;

namespace Songeul.Core.Tests.Matching;

public class LinkPlannerTests
{
    private static readonly Term T = new(2026, 1);
    private static readonly Guid A = Guid.NewGuid();

    private static RosterEntry S(string sn) => new(Guid.NewGuid(), T, sn, "가상" + sn, 2, 2, int.Parse(sn[^2..]), "2-2", null, null);

    private static MatchResult Auto(RosterEntry e) => new(MatchOutcome.AutoLinked, e, [], []);
    private static MatchResult Review(params string[] conflicts) => new(MatchOutcome.NeedsReview, null, [], conflicts);

    private static SubmissionLink Existing(Guid page, Guid? student, Guid? auto, LinkStatus status, bool autoApplied = false)
        => new(A, page, student, auto, status, "{}", null, autoApplied);

    [Fact]
    public void Auto_and_review_are_planned()
    {
        var s1 = S("2201");
        Guid p1 = Guid.NewGuid(), p2 = Guid.NewGuid();

        var plan = LinkPlanner.Plan([(p1, Auto(s1)), (p2, Review("반 칸이 다릅니다."))], []);

        Assert.Equal((s1.StudentId, s1.StudentId, LinkStatus.Auto), (plan[0].StudentId, plan[0].AutoStudentId, plan[0].Status));
        Assert.True(plan[0].AutoApplied);
        Assert.False(plan[1].AutoApplied);
        Assert.Equal(LinkStatus.NeedsReview, plan[1].Status);
        Assert.Null(plan[1].StudentId);
        Assert.Contains("반 칸", plan[1].Note);
    }

    [Fact]
    public void Rerun_keeps_confirmed_links()
    {
        var s1 = S("2201");
        var s2 = S("2202");
        var p1 = Guid.NewGuid();

        var plan = LinkPlanner.Plan([(p1, Auto(s2))], [Existing(p1, s1.StudentId, s1.StudentId, LinkStatus.Confirmed)]);

        var link = Assert.Single(plan);
        Assert.Equal(LinkStatus.Confirmed, link.Status);
        Assert.Equal(s1.StudentId, link.StudentId);
        Assert.Equal(s1.StudentId, link.AutoStudentId);
    }

    [Fact]
    public void Rerun_keeps_unresolved()
    {
        var p1 = Guid.NewGuid();
        var plan = LinkPlanner.Plan([(p1, Auto(S("2201")))], [Existing(p1, null, null, LinkStatus.Unresolved)]);
        Assert.Equal(LinkStatus.Unresolved, Assert.Single(plan).Status);
    }

    [Fact]
    public void Duplicate_auto_links_need_review()
    {
        var s1 = S("2201");
        Guid p1 = Guid.NewGuid(), p2 = Guid.NewGuid();

        var plan = LinkPlanner.Plan([(p1, Auto(s1)), (p2, Auto(s1))], []);

        Assert.All(plan, l => Assert.Equal(LinkStatus.NeedsReview, l.Status));
        Assert.All(plan, l => Assert.Equal(s1.StudentId, l.AutoStudentId));
        Assert.All(plan, l => Assert.Null(l.StudentId));
        Assert.All(plan, l => Assert.Contains("같은 학생", l.Note));
    }

    [Fact]
    public void Auto_conflicting_with_confirmed_needs_review()
    {
        var s1 = S("2201");
        Guid p1 = Guid.NewGuid(), p2 = Guid.NewGuid();

        var plan = LinkPlanner.Plan([(p1, Review()), (p2, Auto(s1))], [Existing(p1, s1.StudentId, null, LinkStatus.Confirmed)]);

        Assert.Equal(LinkStatus.Confirmed, plan[0].Status);
        Assert.Equal(LinkStatus.NeedsReview, plan[1].Status);
        Assert.Contains("확정", plan[1].Note);
    }

    [Fact]
    public void Links_follow_first_page()
    {
        var s1 = S("2201");
        Guid oldFirst = Guid.NewGuid(), newFirst = Guid.NewGuid();

        var plan = LinkPlanner.Plan([(newFirst, Review())], [Existing(oldFirst, s1.StudentId, s1.StudentId, LinkStatus.Confirmed)]);

        var link = Assert.Single(plan);
        Assert.Equal(newFirst, link.FirstPageId);
        Assert.Equal(LinkStatus.NeedsReview, link.Status);
    }

    [Fact]
    public void Demoted_suggestion_changed_by_teacher_is_not_an_auto_error()
    {
        Guid s1 = Guid.NewGuid(), s2 = Guid.NewGuid();
        var stats = LinkStats.From([Existing(Guid.NewGuid(), s2, s1, LinkStatus.Confirmed, autoApplied: false)]);
        Assert.Equal(0, stats.AutoChangedByTeacher);
        Assert.Equal(1, stats.ManualDecisions);
    }

    [Fact]
    public void Confirmed_on_skipped_page_blocks_new_auto()
    {
        var s1 = S("2201");
        Guid p1 = Guid.NewGuid(), p2 = Guid.NewGuid();

        var plan = LinkPlanner.Plan([(p2, Auto(s1))], [Existing(p1, s1.StudentId, null, LinkStatus.Confirmed)], [p1, p2]);

        var link = Assert.Single(plan);
        Assert.Equal(p2, link.FirstPageId);
        Assert.Equal(LinkStatus.NeedsReview, link.Status);
    }

    [Fact]
    public void Untouched_auto_colliding_with_new_auto_are_both_demoted()
    {
        var s1 = S("2201");
        Guid p1 = Guid.NewGuid(), p2 = Guid.NewGuid();

        var plan = LinkPlanner.Plan([(p2, Auto(s1))], [Existing(p1, s1.StudentId, s1.StudentId, LinkStatus.Auto, autoApplied: true)], [p1, p2]);

        Assert.Equal(2, plan.Count);
        Assert.All(plan, l => Assert.Equal(LinkStatus.NeedsReview, l.Status));
        Assert.Contains(plan, l => l.FirstPageId == p1);
    }

    [Fact]
    public void Stats_count_teacher_changes()
    {
        Guid s1 = Guid.NewGuid(), s2 = Guid.NewGuid();
        var stats = LinkStats.From(
        [
            Existing(Guid.NewGuid(), s1, s1, LinkStatus.Auto, autoApplied: true),
            Existing(Guid.NewGuid(), s1, s1, LinkStatus.Confirmed, autoApplied: true),
            Existing(Guid.NewGuid(), s2, s1, LinkStatus.Confirmed, autoApplied: true),
            Existing(Guid.NewGuid(), null, null, LinkStatus.NeedsReview),
            Existing(Guid.NewGuid(), s2, null, LinkStatus.Confirmed),
            Existing(Guid.NewGuid(), null, null, LinkStatus.Unresolved),
        ]);

        Assert.Equal(new LinkStats(6, 1, 1, 3, 1, 1, 2), stats);
    }
}
