using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Recognition;

namespace Songeul.Infrastructure.Tests.Recognition;

public sealed class IdFieldReaderTests : IClassFixture<RecognizerFixture>, IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-idr-{Guid.NewGuid():N}");
    private readonly IdFieldReader _reader;

    private static readonly NormalizedRect NumberBox = new(0.62, 0.17, 0.3, 0.04);
    private static readonly NormalizedRect NameBox = new(0.62, 0.22, 0.3, 0.04);
    private static readonly NormalizedRect ClassBox = new(0.62, 0.12, 0.3, 0.04);

    public IdFieldReaderTests(RecognizerFixture fixture) => _reader = new IdFieldReader(fixture.Recognizer);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static Assignment A(int? fixedGrade, params Region[] regions)
        => new(Guid.NewGuid(), new Term(2026, 1), "과제", new DateOnly(2026, 5, 1), ["2-2"], new AssignmentSettings(1, fixedGrade, regions));

    private ScanPage Page(params (NormalizedRect Box, string Text)[] fields)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.png");
        SyntheticText.Page(path, fields.Select(f => (f.Box.X, f.Box.Y, f.Box.Width, f.Box.Height, f.Text, true)));
        return new ScanPage(Guid.NewGuid(), Guid.NewGuid(), 1, path, null, path, false);
    }

    [Fact]
    public void Reads_student_number_and_name()
    {
        var a = A(null, new Region(RegionKind.StudentNumber, 0, NumberBox), new Region(RegionKind.Name, 0, NameBox),
            new Region(RegionKind.Privacy, 0, new NormalizedRect(0.6, 0.1, 0.35, 0.2)));
        var page = Page((NumberBox, "학번 2201"), (NameBox, "이름 가상하나"));

        var result = _reader.Read(a, [page]);

        Assert.Equal("2201", result.Reading.StudentNumber);
        Assert.Equal("가상하나", result.Reading.Name);
        Assert.Equal(2, result.Fields.Count);
        Assert.DoesNotContain(result.Fields, f => f.Kind == RegionKind.Privacy);
    }

    [Fact]
    public void Reads_class_from_printed_template()
    {
        var a = A(2, new Region(RegionKind.ClassNo, 0, ClassBox));
        var page = Page((ClassBox, "2학년 ( 3 )반"));

        var result = _reader.Read(a, [page]);

        Assert.Equal(3, result.Reading.ClassNo);
        Assert.Equal(2, result.Reading.Grade);
    }

    [Fact]
    public void Disagreeing_regions_of_same_kind_are_conflicts()
    {
        var second = new NormalizedRect(0.62, 0.3, 0.3, 0.04);
        var a = A(null, new Region(RegionKind.StudentNumber, 0, NumberBox), new Region(RegionKind.StudentNumber, 0, second),
            new Region(RegionKind.Name, 0, NameBox));
        var page = Page((NumberBox, "2201"), (second, "2202"), (NameBox, "가상하나"));

        var result = _reader.Read(a, [page]);

        Assert.NotNull(result.Conflicts);
        Assert.Contains(result.Conflicts!, c => c.Contains("2201") && c.Contains("2202"));
    }

    [Fact]
    public void Agreeing_regions_are_not_conflicts()
    {
        var second = new NormalizedRect(0.62, 0.3, 0.3, 0.04);
        var a = A(null, new Region(RegionKind.StudentNumber, 0, NumberBox), new Region(RegionKind.StudentNumber, 0, second));
        var result = _reader.Read(a, [Page((NumberBox, "2201"), (second, "학번 2201"))]);
        Assert.Empty(result.Conflicts ?? []);
        Assert.Equal("2201", result.Reading.StudentNumber);
    }

    [Fact]
    public void Class_only_field_is_not_read_as_grade()
    {
        var a = A(null, new Region(RegionKind.ClassNo, 0, ClassBox));
        var result = _reader.Read(a, [Page((ClassBox, "3"))]);
        Assert.Equal(3, result.Reading.ClassNo);
        Assert.Null(result.Reading.Grade);
    }

    [Fact]
    public void Fixed_grade_overrides()
    {
        var a = A(3, new Region(RegionKind.Grade, 0, ClassBox));
        var page = Page((ClassBox, "2학년"));
        Assert.Equal(3, _reader.Read(a, [page]).Reading.Grade);
    }

    [Fact]
    public void Blank_fields_need_review()
    {
        var a = A(null, new Region(RegionKind.StudentNumber, 0, NumberBox), new Region(RegionKind.Name, 0, NameBox));
        var page = Page((NumberBox, ""), (NameBox, ""));

        var result = _reader.Read(a, [page]);

        Assert.Null(result.Reading.StudentNumber);
        Assert.Null(result.Reading.Name);
        Assert.All(result.Fields, f => Assert.Equal("", f.RawText.Trim()));
    }

    [Fact]
    public void Region_on_missing_second_page_is_skipped()
    {
        var a = new Assignment(Guid.NewGuid(), new Term(2026, 1), "과제", new DateOnly(2026, 5, 1), ["2-2"],
            new AssignmentSettings(2, null, [new Region(RegionKind.Name, 1, NameBox)]));
        var result = _reader.Read(a, [Page((NameBox, "가상하나"))]);
        Assert.Null(result.Reading.Name);
        Assert.Empty(result.Fields);
    }
}
