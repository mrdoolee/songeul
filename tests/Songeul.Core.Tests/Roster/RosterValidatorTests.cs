using Songeul.Core.Roster;

namespace Songeul.Core.Tests.Roster;

public class RosterValidatorTests
{
    private static RosterRow Row(int r, string? sn, string? name, string? g = null, string? c = null, string? n = null, string? label = null, bool uncertain = false)
        => new(r, sn, name, g, c, n, label, uncertain);

    private static RosterValidationResult Validate(params RosterRow[] rows)
        => RosterValidator.Validate(rows, StudentNumberRule.Default);

    [Fact]
    public void Uses_student_number_column_verbatim()
    {
        var result = Validate(Row(2, "0107", "가나다"));
        var row = Assert.Single(result.Rows);
        Assert.Equal("0107", row.StudentNumber);
        Assert.False(row.StudentNumberComposed);
        Assert.Empty(result.Issues);
    }

    [Fact]
    public void Trims_cells()
    {
        var row = Assert.Single(Validate(Row(2, " 0107 ", " 가나다 ", label: " 1-1 ")).Rows);
        Assert.Equal("0107", row.StudentNumber);
        Assert.Equal("가나다", row.Name);
        Assert.Equal("1-1", row.ClassLabel);
    }

    [Fact]
    public void Composes_from_grade_class_number_when_no_student_number()
    {
        var row = Assert.Single(Validate(Row(2, null, "가나다", "2", "10", "1")).Rows);
        Assert.Equal("21001", row.StudentNumber);
        Assert.True(row.StudentNumberComposed);
        Assert.Equal(2, row.Grade);
        Assert.Equal(10, row.ClassNo);
        Assert.Equal(1, row.Number);
    }

    [Fact]
    public void Missing_identity_is_error()
    {
        var result = Validate(Row(2, null, "가나다", "2", null, "1"));
        Assert.Empty(result.Rows);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(RosterIssueKind.MissingIdentity, issue.Kind);
        Assert.True(issue.IsError);
        Assert.Equal(2, issue.SourceRow);
        Assert.True(result.HasErrors);
    }

    [Fact]
    public void Skips_blank_rows_and_reports_partial_rows()
    {
        var result = Validate(Row(2, null, "  "), Row(3, "2201", null));
        Assert.Empty(result.Rows);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(3, issue.SourceRow);
        Assert.Equal(RosterIssueKind.MissingName, issue.Kind);
        Assert.True(issue.IsError);
    }

    [Fact]
    public void Flags_duplicate_student_numbers()
    {
        var result = Validate(Row(2, "2201", "가나다"), Row(3, "2201", "라마바"), Row(4, "2202", "사아자"));
        Assert.Equal("2202", Assert.Single(result.Rows).StudentNumber);
        Assert.Equal(2, result.Issues.Count);
        Assert.All(result.Issues, i => Assert.Equal(RosterIssueKind.DuplicateStudentNumber, i.Kind));
        Assert.Equal([2, 3], result.Issues.Select(i => i.SourceRow).Order());
    }

    [Fact]
    public void Composed_number_colliding_with_explicit_number_is_duplicate()
    {
        var result = Validate(Row(2, "2201", "가나다"), Row(3, null, "라마바", "2", "2", "1"));
        Assert.Empty(result.Rows);
        Assert.Equal(2, result.Issues.Count(i => i.Kind == RosterIssueKind.DuplicateStudentNumber));
    }

    [Fact]
    public void Warns_when_student_number_disagrees_with_grade_class_number()
    {
        var result = Validate(Row(2, "2202", "가나다", "2", "2", "1"));
        Assert.Equal("2202", Assert.Single(result.Rows).StudentNumber);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(RosterIssueKind.StudentNumberMismatch, issue.Kind);
        Assert.False(issue.IsError);
        Assert.False(result.HasErrors);
    }

    [Theory]
    [InlineData("22O1")]
    [InlineData("2201.5")]
    [InlineData("-2201")]
    public void Non_digit_student_number_is_error(string sn)
    {
        var result = Validate(Row(2, sn, "가나다"));
        Assert.Empty(result.Rows);
        Assert.Equal(RosterIssueKind.InvalidNumber, Assert.Single(result.Issues).Kind);
    }

    [Theory]
    [InlineData("이", "1", "1")]
    [InlineData("2", "0", "1")]
    [InlineData("2", "1", "100")]
    public void Invalid_grade_class_number_is_error_when_composing(string g, string c, string n)
    {
        var result = Validate(Row(2, null, "가나다", g, c, n));
        Assert.Empty(result.Rows);
        Assert.Equal(RosterIssueKind.InvalidNumber, Assert.Single(result.Issues).Kind);
    }

    [Fact]
    public void Leading_zero_uncertain_becomes_warning()
    {
        var result = Validate(Row(2, "107", "가나다", uncertain: true));
        Assert.Single(result.Rows);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(RosterIssueKind.LeadingZeroUncertain, issue.Kind);
        Assert.False(issue.IsError);
    }
}
