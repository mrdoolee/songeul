using Songeul.Core.Matching;
using Songeul.Core.Submissions;

namespace Songeul.Core.Tests.Submissions;

public class CurrentSubmissionTests
{
    private static readonly Guid S = Guid.NewGuid();

    private static SubmissionFacts F(int seq, Guid? student, LinkStatus? status, bool done, bool problem = false, bool manual = false)
        => new(Guid.NewGuid(), seq, student, status, done, problem, manual);

    [Fact]
    public void Single_linked_and_done_is_current_and_archived()
    {
        var f = F(1, S, LinkStatus.Confirmed, true);
        var v = Assert.Single(CurrentSubmission.Resolve([f]));
        Assert.Equal((SubmissionRole.Current, ArchiveFolder.Done), (v.Role, v.Folder));
    }

    [Theory]
    [InlineData(null, false, false, ArchiveFolder.Pending)]
    [InlineData(LinkStatus.NeedsReview, true, false, ArchiveFolder.Unsorted)]
    [InlineData(LinkStatus.Unresolved, true, false, ArchiveFolder.Unsorted)]
    [InlineData(LinkStatus.Auto, false, false, ArchiveFolder.Pending)]
    [InlineData(LinkStatus.Auto, true, false, ArchiveFolder.Done)]
    [InlineData(LinkStatus.Confirmed, true, true, ArchiveFolder.Unsorted)]
    public void Folder_follows_link_and_ocr(LinkStatus? status, bool done, bool problem, ArchiveFolder folder)
    {
        Guid? student = status is LinkStatus.Confirmed or LinkStatus.Auto ? S : null;
        Assert.Equal(folder, CurrentSubmission.Resolve([F(1, student, status, done, problem)])[0].Folder);
    }

    [Fact]
    public void Replacement_waits_until_its_ocr_is_done()
    {
        var old = F(1, S, LinkStatus.Confirmed, true);
        var rescan = F(5, S, LinkStatus.Confirmed, false);
        var v = CurrentSubmission.Resolve([old, rescan]);
        Assert.Equal([SubmissionRole.Current, SubmissionRole.WaitingReplacement], v.Select(x => x.Role));
        Assert.Equal(ArchiveFolder.Pending, v[1].Folder);

        var v2 = CurrentSubmission.Resolve([old, rescan with { AllPagesOcrDone = true }]);
        Assert.Equal([SubmissionRole.Previous, SubmissionRole.Current], v2.Select(x => x.Role));
    }

    [Fact]
    public void Incomplete_rescan_does_not_replace_and_is_unsorted()
    {
        var old = F(1, S, LinkStatus.Confirmed, true);
        var rescan = F(5, S, LinkStatus.Confirmed, true) with { GroupProblem = "쪽이 하나뿐입니다." };
        var v = CurrentSubmission.Resolve([old, rescan]);
        Assert.Equal([SubmissionRole.Current, SubmissionRole.WaitingReplacement], v.Select(x => x.Role));
        Assert.Equal(ArchiveFolder.Unsorted, v[1].Folder);
    }

    [Fact]
    public void Nothing_ready_keeps_first_submission_current()
    {
        var old = F(1, S, LinkStatus.Confirmed, false);
        var rescan = F(5, S, LinkStatus.Confirmed, true) with { GroupProblem = "쪽 수" };
        Assert.Equal([SubmissionRole.Current, SubmissionRole.WaitingReplacement], CurrentSubmission.Resolve([old, rescan]).Select(x => x.Role));
    }

    [Fact]
    public void Teacher_designation_wins()
    {
        var old = F(1, S, LinkStatus.Confirmed, true, manual: true);
        var rescan = F(5, S, LinkStatus.Confirmed, true);
        Assert.Equal([SubmissionRole.Current, SubmissionRole.Previous], CurrentSubmission.Resolve([old, rescan]).Select(x => x.Role));
    }
}

public class CorrectionBatchTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid();
    private static readonly Guid P1 = Guid.NewGuid(), P2 = Guid.NewGuid(), P3 = Guid.NewGuid(), P4 = Guid.NewGuid();

    private static CorrectionBatch Batch() => new(new Dictionary<Guid, Guid?> { [P1] = A, [P2] = B, [P3] = C, [P4] = D });

    [Fact]
    public void Four_way_rotation_pulls_in_each_and_applies_together()
    {
        var b = Batch();
        b.Set(P1, B);
        Assert.Contains(b.Items, i => i.FirstPageId == P2 && i.PulledIn && !i.Decided);
        Assert.NotEmpty(b.Problems());
        b.Set(P2, C);
        b.Set(P3, D);
        b.Set(P4, A);
        Assert.Empty(b.Problems());
        var plan = b.Plan();
        Assert.Equal(4, plan.Links.Count);
        Assert.Equal(new Dictionary<Guid, Guid?> { [P1] = B, [P2] = C, [P3] = D, [P4] = A }, b.Result());
    }

    [Fact]
    public void Undecided_can_be_left_unsorted()
    {
        var b = Batch();
        b.Set(P1, B);
        b.MarkUnresolved(P2);
        Assert.Empty(b.Problems());
        Assert.Contains((P2, (Guid?)null), b.Plan().Links);
    }

    [Fact]
    public void Two_submissions_for_one_student_need_designation()
    {
        var b = Batch();
        b.Set(P1, B);
        b.Set(P2, B); // 같은 학생의 다른 답안이라고 교사가 판단
        Assert.Contains(b.Problems(), p => p.Contains("현재 제출본"));
        b.Designate(B, P2);
        Assert.Empty(b.Problems());
        Assert.Equal([(B, P2)], b.Plan().Designations);
    }

    [Fact]
    public void Plan_with_problems_throws()
        => Assert.Throws<InvalidOperationException>(() => { var b = Batch(); b.Set(P1, B); b.Plan(); });

    [Fact]
    public void Removing_item_drops_it()
    {
        var b = Batch();
        b.Set(P3, null);
        Assert.Single(b.Items);
        b.Remove(P3);
        Assert.Empty(b.Items);
    }
}
