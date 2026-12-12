using Songeul.Core.Assignments;
using Songeul.Infrastructure.Recognition;

namespace Songeul.Infrastructure.Tests.Recognition;

public sealed class QuestionTitleReaderTests(RecognizerFixture fixture) : IClassFixture<RecognizerFixture>, IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-qtr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Reads_the_printed_title_on_the_first_line_of_a_boxed_question()
    {
        var path = Path.Combine(_dir, "page.png");
        SyntheticText.Page(path, [
            (0.05, 0.20, 0.90, 0.30, "", true),
            (0.07, 0.21, 0.40, 0.035, "탐구 질문", false),
            (0.07, 0.30, 0.80, 0.04, "물은 왜 끓을까", false),
        ]);
        var reader = new QuestionTitleReader(fixture.Recognizer);

        var title = reader.ReadTitle(path, new NormalizedRect(0.05, 0.20, 0.90, 0.30));

        Assert.Equal("탐구질문", title?.Replace(" ", ""));
    }

    [Fact]
    public void Empty_area_reads_nothing()
    {
        var path = Path.Combine(_dir, "blank.png");
        SyntheticText.Page(path, [(0.05, 0.20, 0.90, 0.30, "", true)]);

        Assert.Null(new QuestionTitleReader(fixture.Recognizer).ReadTitle(path, new NormalizedRect(0.05, 0.20, 0.90, 0.30)));
    }

    [Fact]
    public void First_text_line_skips_thin_specks_and_stops_at_the_first_gap()
    {
        const int w = 200, h = 120;
        var pixels = Enumerable.Repeat((byte)255, w * h).ToArray();
        void Fill(int top, int bottom)
        {
            for (var y = top; y <= bottom; y++)
                for (var x = 20; x < 120; x++) pixels[y * w + x] = 0;
        }
        Fill(5, 6);      // 얇은 얼룩
        Fill(20, 40);    // 첫 줄
        Fill(70, 90);    // 둘째 줄

        var line = QuestionTitleReader.FirstTextLine(new GrayImage(w, h, pixels));

        Assert.NotNull(line);
        Assert.InRange(line!.Height, 21, 25);
    }

    [Theory]
    [InlineData("  1. 탐구  질문 : ", "1. 탐구 질문")]
    [InlineData("-가설-", "가설")]
    public void Tidy_trims_spaces_and_punctuation(string raw, string expected)
        => Assert.Equal(expected, QuestionTitleReader.Tidy(raw));
}
