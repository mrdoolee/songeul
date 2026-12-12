using Songeul.Infrastructure.Recognition;

namespace Songeul.Infrastructure.Tests.Recognition;

public sealed class TextLineRecognizerTests : IClassFixture<RecognizerFixture>
{
    private readonly TextLineRecognizer _rec;

    public TextLineRecognizerTests(RecognizerFixture fixture) => _rec = fixture.Recognizer;

    [Fact]
    public void Reads_printed_digits()
    {
        var r = _rec.Recognize(SyntheticText.Line("2201"));
        Assert.Equal("2201", r.Text);
        Assert.InRange(r.Confidence, 0.5, 1.0);
    }

    [Fact]
    public void Reads_printed_name()
        => Assert.Equal("가상학생", _rec.Recognize(SyntheticText.Line("가상학생", "Batang")).Text);

    [Fact]
    public void Any_height_is_resized()
        => Assert.Equal("21001", _rec.Recognize(SyntheticText.Line("21001", size: 90)).Text);

    [Fact]
    public void Blank_line_is_empty()
        => Assert.Equal("", _rec.Recognize(SyntheticText.Blank(200, 48)).Text.Trim());

    [Fact]
    public void Dictionary_not_matching_model_is_rejected()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"songeul-baddict-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.Copy(Path.Combine(TextLineRecognizer.DefaultModelDirectory, "rec.onnx"), Path.Combine(dir, "rec.onnx"));
            File.WriteAllText(Path.Combine(dir, "dict.txt"), "가");
            Assert.Throws<InvalidDataException>(() => new TextLineRecognizer(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Missing_model_throws()
        => Assert.Throws<FileNotFoundException>(() => new TextLineRecognizer(Path.Combine(Path.GetTempPath(), "없는-모델")));
}

public sealed class RecognizerFixture : IDisposable
{
    public TextLineRecognizer Recognizer { get; } = new(TextLineRecognizer.DefaultModelDirectory);
    public void Dispose() => Recognizer.Dispose();
}
