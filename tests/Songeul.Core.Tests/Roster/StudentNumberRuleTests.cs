using Songeul.Core.Roster;

namespace Songeul.Core.Tests.Roster;

public class StudentNumberRuleTests
{
    [Theory]
    [InlineData(2, 2, 1, "2201")]
    [InlineData(2, 10, 1, "21001")]
    [InlineData(1, 3, 28, "1328")]
    public void Default_rule_composes(int g, int c, int n, string expected)
        => Assert.Equal(expected, StudentNumberRule.Default.Compose(g, c, n));

    [Fact]
    public void Class_pad_two_and_number_pad_three()
        => Assert.Equal("202001", new StudentNumberRule(2, 3).Compose(2, 2, 1));

    [Fact]
    public void Number_wider_than_pad_is_rejected()
        => Assert.Throws<ArgumentOutOfRangeException>(() => StudentNumberRule.Default.Compose(2, 1, 100));

    [Theory]
    [InlineData(1, 2)]
    [InlineData(0, 1)]
    [InlineData(0, 4)]
    public void Unsupported_pads_are_rejected(int classPad, int numberPad)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new StudentNumberRule(classPad, numberPad));

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(1, 1, 0)]
    public void Non_positive_parts_are_rejected(int g, int c, int n)
        => Assert.Throws<ArgumentOutOfRangeException>(() => StudentNumberRule.Default.Compose(g, c, n));
}
