using Songeul.Core.Domain;
using Songeul.Infrastructure.Ocr;

namespace Songeul.Infrastructure.Tests.Ocr;

public class OutboundPolicyTests
{
    private static readonly RosterEntry Student = new(Guid.NewGuid(), new Term(2026, 1), "2201", "가상학생", 2, 2, 1, "2-2", null, null);

    [Theory]
    [InlineData("- 가상학생의 질문")]
    [InlineData("- 가상 학생 질문")]
    [InlineData("- 가 상학  생")]
    public void Student_names_are_caught_even_with_spaces(string text)
        => Assert.Contains("학생 이름", OutboundPolicy.Check(text, [Student]));

    [Fact]
    public void Student_number_and_paths_are_caught_and_plain_text_passes()
    {
        Assert.Contains("학번", OutboundPolicy.Check("- 2201번 답", [Student]));
        Assert.Contains("경로", OutboundPolicy.Check(@"- C:\temp\a.png", [Student]));
        Assert.Null(OutboundPolicy.Check("- 탐구 질문 (위에서 20~45%, 왼쪽에서 5~95%)", [Student]));
    }
}
