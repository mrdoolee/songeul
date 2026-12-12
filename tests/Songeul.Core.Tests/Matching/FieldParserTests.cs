using Songeul.Core.Assignments;
using Songeul.Core.Matching;

namespace Songeul.Core.Tests.Matching;

public class FieldParserTests
{
    [Theory]
    [InlineData("학번 2201", "2201")]
    [InlineData("학번2201", "2201")]
    [InlineData("2201", "2201")]
    [InlineData("21001", "21001")]
    [InlineData("2201 2202", "2201")]
    [InlineData("학 번: 0107", "0107")]
    public void Student_number_found(string text, string expected) => Assert.Equal(expected, FieldParser.StudentNumber(text));

    [Theory]
    [InlineData("221")]
    [InlineData("220123")]
    [InlineData("")]
    [InlineData("학번")]
    public void Student_number_needs_4_or_5_digits(string text) => Assert.Null(FieldParser.StudentNumber(text));

    [Theory]
    [InlineData("이름 도민솔", "도민솔")]
    [InlineData("이름도민솔", "도민솔")]
    [InlineData("성명:가상학생", "가상학생")]
    [InlineData("  가 혁 ", "가혁")]
    public void Printed_labels_are_removed(string text, string expected) => Assert.Equal(expected, FieldParser.Name(text));

    [Theory]
    [InlineData("1234")]
    [InlineData("이름")]
    [InlineData("가")]
    [InlineData("")]
    public void Name_rejects_non_name(string text) => Assert.Null(FieldParser.Name(text));

    [Theory]
    [InlineData("2학년(2 )반", RegionKind.ClassNo, 2)]
    [InlineData("2학년(10)반", RegionKind.ClassNo, 10)]
    [InlineData("2학년(2)반", RegionKind.Grade, 2)]
    [InlineData("( 3 )반", RegionKind.ClassNo, 3)]
    [InlineData("7", RegionKind.Number, 7)]
    [InlineData("07번", RegionKind.Number, 7)]
    [InlineData("번호 12", RegionKind.Number, 12)]
    public void Small_numbers_parsed(string text, RegionKind kind, int expected) => Assert.Equal(expected, FieldParser.SmallNumber(text, kind));

    [Theory]
    [InlineData("", RegionKind.ClassNo)]
    [InlineData("반", RegionKind.ClassNo)]
    [InlineData("123", RegionKind.Number)]
    public void Small_number_null_when_unreadable(string text, RegionKind kind) => Assert.Null(FieldParser.SmallNumber(text, kind));
}
