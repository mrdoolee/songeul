using Songeul.Core.Assignments;
using Songeul.Infrastructure.Recognition;

namespace Songeul.Infrastructure.Tests.Recognition;

public sealed class FieldImageCropperTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-crop-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static int DarkCount(GrayImage img) => img.Pixels.Count(p => p < 128);

    [Fact]
    public void Crop_takes_normalized_region()
    {
        var page = Path.Combine(_dir, "page.png");
        SyntheticText.Page(page, [(0.5, 0.5, 0.25, 0.25, "", true)]);

        var crop = FieldImageCropper.Crop(page, new NormalizedRect(0.5, 0.5, 0.25, 0.25));

        Assert.InRange(crop.Width, 309, 311);   // 1240 * 0.25
        Assert.InRange(crop.Height, 437, 440);  // 1754 * 0.25
        Assert.True(crop[0, crop.Height / 2] < 128, "왼쪽 테두리가 잘린 영역의 가장자리에 있어야 한다");
    }

    [Fact]
    public void Table_lines_are_removed()
    {
        var page = Path.Combine(_dir, "page.png");
        SyntheticText.Page(page, [(0.6, 0.1, 0.3, 0.05, "2201", true)]);
        var crop = FieldImageCropper.Crop(page, new NormalizedRect(0.6, 0.1, 0.3, 0.05));

        var cleaned = FieldImageCropper.Clean(crop);

        Assert.True(cleaned.Width < crop.Width - 40, $"잉크 경계로 줄어야 한다: {cleaned.Width} / {crop.Width}");
        Assert.True(cleaned.Height < crop.Height, "위아래 테두리가 빠져야 한다");
        for (var y = 0; y < cleaned.Height; y++)
            Assert.True(cleaned[0, y] > 128 || cleaned[1, y] > 128 || y < 4 || y >= cleaned.Height - 4);
        Assert.True(DarkCount(cleaned) > 50);
    }

    [Fact]
    public void Empty_field_gives_blank_line()
    {
        var page = Path.Combine(_dir, "page.png");
        SyntheticText.Page(page, [(0.6, 0.1, 0.3, 0.05, "", true)]);

        var line = FieldImageCropper.ToLine(FieldImageCropper.Clean(FieldImageCropper.Crop(page, new NormalizedRect(0.6, 0.1, 0.3, 0.05))));

        Assert.Equal(48, line.Height);
        Assert.Equal(0, DarkCount(line));
    }

    [Fact]
    public void To_line_has_recognizer_height()
    {
        var line = FieldImageCropper.ToLine(SyntheticText.Line("2201", size: 90));
        Assert.Equal(TextLineRecognizer.InputHeight, line.Height);
    }
}
