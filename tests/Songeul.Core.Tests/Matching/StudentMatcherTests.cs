using Songeul.Core.Domain;
using Songeul.Core.Matching;

namespace Songeul.Core.Tests.Matching;

public class HangulDistanceTests
{
    [Theory]
    [InlineData("도민솔", "도미솔", 1)]   // 종성 ㄴ
    [InlineData("도민솔", "도민솔", 0)]
    [InlineData("도하은", "도하운", 1)]   // 중성 ㅡ→ㅜ
    [InlineData("도호솔", "도효솔", 1)]   // 중성 ㅗ→ㅛ
    [InlineData("가혁", "가혁수", 2)]     // 초성 ㅅ, 중성 ㅜ 추가
    public void Hangul_distance_counts_jamo(string a, string b, int expected)
        => Assert.Equal(expected, HangulDistance.Compute(a, b));

    [Fact]
    public void Non_hangul_compares_by_char() => Assert.Equal(1, HangulDistance.Compute("AB", "AC"));
}

public class StudentMatcherTests
{
    private static readonly Term T = new(2026, 1);

    private static RosterEntry E(string sn, string name, int grade, int cls, int no)
        => new(Guid.NewGuid(), T, sn, name, grade, cls, no, $"{grade}-{cls}", null, null);

    private static readonly RosterEntry A = E("2201", "가상하나", 2, 2, 1);
    private static readonly RosterEntry B = E("2202", "가상두리", 2, 2, 2);
    private static readonly RosterEntry C = E("2101", "가상세찌", 2, 1, 1);
    private static readonly RosterEntry D = E("2210", "가상네찌", 2, 2, 10);
    private static readonly RosterEntry[] Roster = [A, B, C, D];

    [Fact]
    public void Exact_number_and_name_auto_links()
    {
        var r = StudentMatcher.Match(new IdFieldReading("2201", null, null, null, "가상하나"), Roster);
        Assert.Equal(MatchOutcome.AutoLinked, r.Outcome);
        Assert.Same(A, r.Linked);
        Assert.Empty(r.Conflicts);
    }

    [Fact]
    public void Class_number_and_name_auto_links_without_student_number()
    {
        var r = StudentMatcher.Match(new IdFieldReading(null, 2, 2, 1, "가상하나"), Roster);
        Assert.Equal(MatchOutcome.AutoLinked, r.Outcome);
        Assert.Same(A, r.Linked);
    }

    [Fact]
    public void Class_and_student_number_and_name_auto_link()
    {
        var r = StudentMatcher.Match(new IdFieldReading("2201", null, 2, null, "가상하나"), Roster);
        Assert.Equal(MatchOutcome.AutoLinked, r.Outcome);
    }

    [Fact]
    public void Field_conflict_blocks_auto_link()
    {
        // 반 칸은 1, 학번 칸은 2반 학생 2201
        var r = StudentMatcher.Match(new IdFieldReading("2201", null, 1, null, "가상하나"), Roster);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
        Assert.Null(r.Linked);
        Assert.NotEmpty(r.Conflicts);
    }

    [Fact]
    public void Supplied_number_field_without_match_blocks_auto_link()
    {
        // 학번 2201 + 이름 일치, 그런데 번호 칸 9번은 아무와도 맞지 않음
        var r = StudentMatcher.Match(new IdFieldReading("2201", 2, 2, 9, "가상하나"), Roster);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
        Assert.NotEmpty(r.Conflicts);
    }

    [Fact]
    public void Wrong_student_number_with_matching_class_number_blocks_auto_link()
    {
        var r = StudentMatcher.Match(new IdFieldReading("2299", 2, 2, 1, "가상하나"), Roster);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
        Assert.NotEmpty(r.Conflicts);
    }

    [Fact]
    public void Class_from_label_is_verified_when_class_no_missing()
    {
        var labeled = new RosterEntry(Guid.NewGuid(), T, "01008", "가상하나", null, null, null, "1-10", null, null);
        var wrong = StudentMatcher.Match(new IdFieldReading("01008", null, 2, null, "가상하나"), [labeled]);
        Assert.Equal(MatchOutcome.NeedsReview, wrong.Outcome);
        Assert.NotEmpty(wrong.Conflicts);

        var right = StudentMatcher.Match(new IdFieldReading("01008", null, 10, null, "가상하나"), [labeled]);
        Assert.Equal(MatchOutcome.AutoLinked, right.Outcome);
    }

    [Fact]
    public void Unverifiable_class_blocks_auto_link()
    {
        var labeled = new RosterEntry(Guid.NewGuid(), T, "0107", "가상하나", null, null, null, "과학반", null, null);
        var r = StudentMatcher.Match(new IdFieldReading("0107", null, 1, null, "가상하나"), [labeled]);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
    }

    [Fact]
    public void Name_disagreeing_with_number_blocks_auto_link()
    {
        var r = StudentMatcher.Match(new IdFieldReading("2201", null, null, null, "가상두리"), Roster);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
        Assert.NotEmpty(r.Conflicts);
        Assert.Contains(r.Candidates, c => c.Entry == A);
        Assert.Contains(r.Candidates, c => c.Entry == B);
    }

    [Fact]
    public void Misread_digit_gives_candidates_not_link()
    {
        // 학번 2210이 읽혔지만 이름은 2201 학생
        var r = StudentMatcher.Match(new IdFieldReading("2210", null, null, null, "가상하나"), Roster);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
        Assert.Same(A, r.Candidates[0].Entry);
    }

    [Fact]
    public void Number_only_without_name_needs_review()
    {
        var r = StudentMatcher.Match(new IdFieldReading("2201", null, null, null, null), Roster);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
        Assert.Same(A, r.Candidates[0].Entry);
    }

    [Fact]
    public void Homonyms_need_review()
    {
        var twin = E("2105", "가상하나", 2, 1, 5);
        var r = StudentMatcher.Match(new IdFieldReading(null, null, null, null, "가상하나"), [.. Roster, twin]);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
        Assert.Equal(2, r.Candidates.Count(c => c.Entry.Name == "가상하나"));
    }

    [Fact]
    public void Close_name_typo_is_candidate()
    {
        var r = StudentMatcher.Match(new IdFieldReading(null, null, null, null, "가상하노"), Roster);
        Assert.Equal(MatchOutcome.NeedsReview, r.Outcome);
        Assert.Same(A, r.Candidates[0].Entry);
    }

    [Fact]
    public void Nothing_close_is_no_candidate()
    {
        var r = StudentMatcher.Match(new IdFieldReading("9999", null, null, null, "전혀다른"), Roster);
        Assert.Equal(MatchOutcome.NoCandidate, r.Outcome);
        Assert.Empty(r.Candidates);
    }

    [Fact]
    public void Candidates_capped_at_five()
    {
        var many = Enumerable.Range(1, 9).Select(i => E($"230{i}", "가상하나", 2, 3, i)).ToArray();
        var r = StudentMatcher.Match(new IdFieldReading(null, null, null, null, "가상하나"), many);
        Assert.Equal(5, r.Candidates.Count);
    }

}
