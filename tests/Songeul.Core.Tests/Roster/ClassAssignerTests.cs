using Songeul.Core.Roster;

namespace Songeul.Core.Tests.Roster;

public class ClassAssignerTests
{
    private static ValidRosterRow Row(int r, string sn, int? g = null, int? c = null, string? label = null)
        => new(r, sn, "가상학생", g, c, null, label, false);

    [Fact]
    public void ClassLabel_column_wins()
    {
        var result = ClassAssigner.Assign([Row(2, "2201", 2, 2, "과학반")], [new PrefixMapping("22", "2-9")]);
        Assert.Equal("과학반", Assert.Single(result).ClassLabel);
    }

    [Fact]
    public void Grade_class_used_when_no_label()
    {
        var result = ClassAssigner.Assign([Row(2, "21001", 2, 10)], []);
        var a = Assert.Single(result);
        Assert.Equal("2-10", a.ClassLabel);
        Assert.Null(a.Problem);
        Assert.Equal(2, a.SourceRow);
    }

    [Fact]
    public void Longest_prefix_wins()
    {
        PrefixMapping[] prefixes = [new("21", "2-1"), new("210", "2-10")];
        var result = ClassAssigner.Assign([Row(2, "21001"), Row(3, "2115")], prefixes);
        Assert.Equal(["2-10", "2-1"], result.Select(a => a.ClassLabel));
    }

    [Fact]
    public void Same_prefix_two_classes_is_reported()
    {
        var problems = ClassAssigner.ValidatePrefixes([new("21", "2-1"), new("21", "2-2"), new("22", "2-2")]);
        var problem = Assert.Single(problems);
        Assert.Contains("21", problem);
    }

    [Fact]
    public void Unassigned_row_reports_problem()
    {
        var result = ClassAssigner.Assign([Row(2, "3301")], [new PrefixMapping("21", "2-1")]);
        var a = Assert.Single(result);
        Assert.Null(a.ClassLabel);
        Assert.NotNull(a.Problem);
    }
}
