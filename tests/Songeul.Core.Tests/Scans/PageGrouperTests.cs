using Songeul.Core.Scans;

namespace Songeul.Core.Tests.Scans;

public class PageGrouperTests
{
    private static readonly Guid A = Guid.NewGuid();

    private static ScanPage P(int seq, bool start = false)
        => new(Guid.NewGuid(), A, seq, $"src{seq}.jpg", null, $"work{seq}.jpg", start);

    private static int[][] Seqs(IReadOnlyList<SubmissionGroup> groups)
        => groups.Select(g => g.Pages.Select(p => p.Sequence).ToArray()).ToArray();

    [Fact]
    public void One_page_mode_one_per_page()
    {
        var groups = PageGrouper.Group([P(1), P(2), P(3)], 1);
        Assert.Equal([[1], [2], [3]], Seqs(groups));
        Assert.All(groups, g => Assert.Null(g.Warning));
    }

    [Fact]
    public void Two_page_mode_pairs_in_order()
    {
        var groups = PageGrouper.Group([P(1), P(2), P(3), P(4)], 2);
        Assert.Equal([[1, 2], [3, 4]], Seqs(groups));
        Assert.All(groups, g => Assert.Null(g.Warning));
    }

    [Fact]
    public void Three_page_mode_groups_by_three_and_flags_short_last()
    {
        var groups = PageGrouper.Group([P(1), P(2), P(3), P(4), P(5), P(6), P(7), P(8)], 3);
        Assert.Equal([[1, 2, 3], [4, 5, 6], [7, 8]], Seqs(groups));
        Assert.Null(groups[0].Warning);
        Assert.Null(groups[1].Warning);
        Assert.Equal(PageGrouper.MissingPagesWarning, groups[2].Warning);
    }

    [Fact]
    public void Four_page_mode_starting_new_submission_regroups_rest()
    {
        var groups = PageGrouper.Group([P(1), P(2), P(3), P(4, start: true), P(5), P(6), P(7)], 4);
        Assert.Equal([[1, 2, 3], [4, 5, 6, 7]], Seqs(groups));
        Assert.NotNull(groups[0].Warning);
        Assert.Null(groups[1].Warning);
    }

    [Fact]
    public void Attached_page_completes_a_three_page_submission()
    {
        var missing = P(7) with { AttachedTo = null };
        var pages = new List<ScanPage> { P(1), P(2), P(3), P(4), P(5) };
        var first = PageGrouper.Group(pages, 3);
        Assert.Equal(PageGrouper.MissingPagesWarning, first[1].Warning);
        pages.Add(missing with { AttachedTo = first[1].Pages[0].Id });
        var fixedUp = PageGrouper.Group(pages, 3);
        Assert.Equal([[1, 2, 3], [4, 5, 7]], Seqs(fixedUp));
        Assert.All(fixedUp, g => Assert.Null(g.Warning));
    }

    [Fact]
    public void Attached_page_goes_into_the_slot_the_teacher_chose()
    {
        // 3쪽 학습지의 1·3쪽만 먼저 스캔했고, 빠진 2쪽을 나중에 가져와 둘째 자리에 붙인다.
        var pages = new List<ScanPage> { P(1), P(2), P(3), P(4), P(5) };
        var target = PageGrouper.Group(pages, 3)[1];
        pages.Add(P(9) with { AttachedTo = target.Pages[0].Id, AttachedSlot = 2 });
        var groups = PageGrouper.Group(pages, 3);
        Assert.Equal([[1, 2, 3], [4, 9, 5]], Seqs(groups));
        Assert.Null(groups[1].Warning);
    }

    [Fact]
    public void Recovered_first_page_goes_in_front_and_keeps_the_submission_key()
    {
        var pages = new List<ScanPage> { P(1), P(2) };
        var key = PageGrouper.Group(pages, 3)[0].Pages[0].Id;
        pages.Add(P(7) with { AttachedTo = key, AttachedSlot = 1 });
        var group = Assert.Single(PageGrouper.Group(pages, 3));
        Assert.Equal([7, 1, 2], group.Pages.Select(p => p.Sequence));
        // 연결·OCR 결과가 붙어 있는 제출 건 열쇠는 그대로다.
        Assert.Equal(key, group.Key);
        // 같은 제출 건에 하나 더 붙여도 같은 열쇠로 찾는다.
        pages.Add(P(8) with { AttachedTo = key });
        Assert.Equal([7, 1, 2, 8], Assert.Single(PageGrouper.Group(pages, 3)).Pages.Select(p => p.Sequence));
    }

    [Fact]
    public void Two_pages_in_the_same_slot_are_flagged()
    {
        var pages = new List<ScanPage> { P(1), P(2) };
        var key = PageGrouper.Group(pages, 4)[0].Key;
        pages.Add(P(5) with { AttachedTo = key, AttachedSlot = 2 });
        pages.Add(P(6) with { AttachedTo = key, AttachedSlot = 2 });
        var group = Assert.Single(PageGrouper.Group(pages, 4));
        Assert.Equal(4, group.Pages.Count);
        Assert.Equal(PageGrouper.SlotConflictWarning, group.Warning);
    }

    [Fact]
    public void Slot_beyond_the_end_appends()
    {
        var pages = new List<ScanPage> { P(1), P(2) };
        var key = PageGrouper.Group(pages, 3)[0].Key;
        pages.Add(P(5) with { AttachedTo = key, AttachedSlot = 9 });
        Assert.Equal([1, 2, 5], Assert.Single(PageGrouper.Group(pages, 3)).Pages.Select(p => p.Sequence));
    }

    [Fact]
    public void Odd_page_count_flags_last()
    {
        var groups = PageGrouper.Group([P(1), P(2), P(3)], 2);
        Assert.Equal([[1, 2], [3]], Seqs(groups));
        Assert.Null(groups[0].Warning);
        Assert.NotNull(groups[1].Warning);
    }

    [Fact]
    public void Starting_new_submission_regroups_rest()
    {
        var third = PageGrouper.Group([P(1), P(2), P(3, start: true), P(4), P(5)], 2);
        Assert.Equal([[1, 2], [3, 4], [5]], Seqs(third));

        var second = PageGrouper.Group([P(1), P(2, start: true), P(3), P(4), P(5)], 2);
        Assert.Equal([[1], [2, 3], [4, 5]], Seqs(second));
        Assert.NotNull(second[0].Warning);
        Assert.Null(second[1].Warning);
    }

    [Fact]
    public void Start_flag_is_ignored_in_one_page_mode()
        => Assert.Equal([[1], [2]], Seqs(PageGrouper.Group([P(1), P(2, start: true)], 1)));

    [Fact]
    public void Pages_sorted_by_sequence()
        => Assert.Equal([[1, 2], [3, 4]], Seqs(PageGrouper.Group([P(3), P(1), P(4), P(2)], 2)));

    [Fact]
    public void Empty_input_gives_no_groups()
        => Assert.Empty(PageGrouper.Group([], 2));

    [Fact]
    public void Missing_page_attaches_to_its_submission()
    {
        var p1 = P(1); var p3 = P(3); var p4 = P(4);
        var late = P(5) with { AttachedTo = p1.Id };
        // 1쪽만 낸 학생(p1, p3 경계는 교사가 지정) 뒤에 나중에 가져온 쪽을 붙인다.
        var groups = PageGrouper.Group([p1, p3 with { StartsSubmission = true }, p4, late], 2);
        Assert.Equal([[1, 5], [3, 4]], Seqs(groups));
        Assert.All(groups, g => Assert.Null(g.Warning));
    }

    [Fact]
    public void Attaching_too_many_or_to_missing_target_warns()
    {
        var p1 = P(1); var p2 = P(2);
        var groups = PageGrouper.Group([p1, p2, P(3) with { AttachedTo = p1.Id }, P(4) with { AttachedTo = Guid.NewGuid() }], 2);
        Assert.Equal(PageGrouper.TooManyPagesWarning, groups[0].Warning);
        Assert.Equal(PageGrouper.MissingTargetWarning, groups[^1].Warning);
    }

    [Fact]
    public void Attaching_does_not_shift_other_groups()
    {
        var p1 = P(1); var p2 = P(2); var p3 = P(3); var p4 = P(4); var p5 = P(5);
        var groups = PageGrouper.Group([p1, p2 with { AttachedTo = p5.Id }, p3, p4, p5], 2);
        Assert.Equal([[1], [3, 4], [5, 2]], Seqs(groups));
    }
}
