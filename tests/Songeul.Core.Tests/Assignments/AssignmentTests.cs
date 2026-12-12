using Songeul.Core.Assignments;
using Songeul.Core.Domain;

namespace Songeul.Core.Tests.Assignments;

public class AssignmentTests
{
    private static readonly Term T = new(2026, 1);
    private static readonly DateOnly Day = new(2026, 5, 10);

    private static RosterEntry E(string sn, string label, DateOnly? enrolled = null, DateOnly? withdrawn = null)
        => new(Guid.NewGuid(), T, sn, "가상" + sn, 2, 2, 1, label, enrolled, withdrawn);

    [Fact]
    public void Targets_by_class_and_dates()
    {
        var always = E("2201", "2-2");
        var enrolledBefore = E("2202", "2-2", enrolled: new DateOnly(2026, 4, 1));
        var enrolledAfter = E("2203", "2-2", enrolled: new DateOnly(2026, 6, 1));
        var withdrawnBefore = E("2204", "2-2", withdrawn: new DateOnly(2026, 5, 1));
        var withdrawnLater = E("2205", "2-2", withdrawn: new DateOnly(2026, 7, 1));
        var enrolledSameDay = E("2206", "2-2", enrolled: Day);

        var targets = AssignmentTargets.Select([always, enrolledBefore, enrolledAfter, withdrawnBefore, withdrawnLater, enrolledSameDay], ["2-2"], Day);

        Assert.Equal(["2201", "2202", "2205", "2206"], targets.Select(t => t.StudentNumber));
    }

    [Fact]
    public void Backdated_assignment_uses_event_history()
    {
        // 5/17 전입, 5/21 전출, 5/23 재전입. 현재 필드는 마지막 상태(전입 5/23, 전출 없음).
        var e = E("2201", "2-2", enrolled: new DateOnly(2026, 5, 23));
        var history = new Dictionary<Guid, IReadOnlyList<Core.Roster.RosterEvent>>
        {
            [e.StudentId] =
            [
                new(e.StudentId, T, Core.Roster.RosterEventKind.Enrolled, new DateOnly(2026, 5, 17)),
                new(e.StudentId, T, Core.Roster.RosterEventKind.Withdrawn, new DateOnly(2026, 5, 21)),
                new(e.StudentId, T, Core.Roster.RosterEventKind.Reenrolled, new DateOnly(2026, 5, 23)),
            ],
        };

        Assert.Single(AssignmentTargets.Select([e], ["2-2"], new DateOnly(2026, 5, 20), history));
        Assert.Empty(AssignmentTargets.Select([e], ["2-2"], new DateOnly(2026, 5, 22), history));
        Assert.Empty(AssignmentTargets.Select([e], ["2-2"], new DateOnly(2026, 5, 16), history));
        Assert.Single(AssignmentTargets.Select([e], ["2-2"], new DateOnly(2026, 5, 24), history));
    }

    [Fact]
    public void Withdrawal_only_history_means_enrolled_before()
    {
        var e = E("2201", "2-2", withdrawn: new DateOnly(2026, 5, 21));
        var history = new Dictionary<Guid, IReadOnlyList<Core.Roster.RosterEvent>>
        {
            [e.StudentId] = [new(e.StudentId, T, Core.Roster.RosterEventKind.Withdrawn, new DateOnly(2026, 5, 21))],
        };
        Assert.Single(AssignmentTargets.Select([e], ["2-2"], new DateOnly(2026, 5, 20), history));
        Assert.Empty(AssignmentTargets.Select([e], ["2-2"], new DateOnly(2026, 5, 21), history));
    }

    [Fact]
    public void Withdrawn_on_assigned_day_is_excluded()
        => Assert.Empty(AssignmentTargets.Select([E("2201", "2-2", withdrawn: Day)], ["2-2"], Day));

    [Fact]
    public void Targets_ignore_other_classes()
        => Assert.Equal(["2201"], AssignmentTargets.Select([E("2201", "2-2"), E("2101", "2-1")], ["2-2"], Day).Select(t => t.StudentNumber));

    [Theory]
    [InlineData(-0.1, 0, 0.5, 0.5)]
    [InlineData(0.6, 0, 0.5, 0.5)]
    [InlineData(0, 0, 0, 0.5)]
    [InlineData(0, 0.7, 0.5, 0.5)]
    public void Rect_out_of_range_throws(double x, double y, double w, double h)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new NormalizedRect(x, y, w, h));

    [Fact]
    public void Region_page_must_fit_pages_per_submission()
    {
        var onSecondPage = new Region(RegionKind.Name, 1, new NormalizedRect(0.7, 0.1, 0.2, 0.05));
        Assert.Throws<ArgumentException>(() => new AssignmentSettings(1, null, [onSecondPage]));
        Assert.Single(new AssignmentSettings(2, null, [onSecondPage]).Regions);
    }

    [Fact]
    public void Pages_per_submission_has_a_maximum()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new AssignmentSettings(AssignmentSettings.MaxPagesPerSubmission + 1, null, []));

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(AssignmentSettings.MaxPagesPerSubmission)]
    public void Settings_allow_more_than_two_pages(int pages)
    {
        var last = new Region(RegionKind.Privacy, pages - 1, new NormalizedRect(0.1, 0.1, 0.2, 0.1));
        var s = new AssignmentSettings(pages, null, [last], [new QuestionSpec("끝 문항", null, Area: new QuestionArea(pages - 1, new NormalizedRect(0.1, 0.5, 0.8, 0.2)))]);
        Assert.Equal(pages, s.PagesPerSubmission);
        Assert.Throws<ArgumentException>(() => new AssignmentSettings(pages, null, [last with { PageIndex = pages }]));
    }

    [Fact]
    public void Zero_pages_rejected()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new AssignmentSettings(0, null, []));

    [Fact]
    public void Safe_name_replaces_invalid_chars()
        => Assert.Equal("과제_1_2", AssignmentFolders.SafeName("과제:1/2"));

    [Fact]
    public void Safe_name_trims_trailing_dots_and_spaces()
        => Assert.Equal("과제", AssignmentFolders.SafeName(" 과제. "));

    [Fact]
    public void Paths_follow_layout()
    {
        var a = new Assignment(Guid.NewGuid(), T, "IV-1-3 원소", Day, ["2-2"], new AssignmentSettings(1, 2, []));
        var p = AssignmentFolders.For(@"C:\work", a);
        Assert.Equal(@"C:\work\2026-1\IV-1-3 원소", p.Root);
        Assert.Equal(@"C:\work\2026-1\IV-1-3 원소\처리전", p.Pending);
        Assert.Equal(@"C:\work\2026-1\IV-1-3 원소\처리됨", p.Done);
        Assert.Equal(@"C:\work\2026-1\IV-1-3 원소\분류안됨", p.Unsorted);
    }
}
