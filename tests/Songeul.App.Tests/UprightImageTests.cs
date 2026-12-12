using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.App.Views;
using Songeul.Infrastructure.Ocr;

namespace Songeul.App.Tests;

/// <summary>화면에서 그리고 확인하는 이미지가 개인정보를 실제로 지우는 Redactor와 같은 방향으로 서는지.</summary>
public class UprightImageTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Matches_redactor_orientation(int orientation)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"songeul-up-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, $"o{orientation}.jpg");
            WriteQuadrants(path, 80, 40, orientation);

            var shown = UprightImage.Load(path)!;
            var (w, h, bgra) = Redactor.DecodeUpright(path);
            Assert.Equal(w, shown.PixelWidth);
            Assert.Equal(h, shown.PixelHeight);

            var mine = Pixels(shown);
            foreach (var (x, y) in new[] { (w / 4, h / 4), (w * 3 / 4, h / 4), (w / 4, h * 3 / 4), (w * 3 / 4, h * 3 / 4) })
            {
                var i = (y * w + x) * 4;
                for (var c = 0; c < 3; c++)
                    Assert.InRange(Math.Abs(mine[i + c] - bgra[i + c]), 0, 60);
            }

            // 줄여 읽어도 세운 뒤 너비가 요청한 너비다.
            Assert.Equal(20, UprightImage.Load(path, 20)!.PixelWidth);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>네 귀퉁이가 다른 색(빨강·초록·파랑·흰색)인 JPEG에 EXIF 방향을 붙여 쓴다.</summary>
    private static void WriteQuadrants(string path, int width, int height, int orientation)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var (b, g, r) = (x < width / 2, y < height / 2) switch
                {
                    (true, true) => (0, 0, 255),
                    (false, true) => (0, 255, 0),
                    (true, false) => (255, 0, 0),
                    _ => (255, 255, 255),
                };
                var i = (y * width + x) * 4;
                pixels[i] = (byte)b;
                pixels[i + 1] = (byte)g;
                pixels[i + 2] = (byte)r;
                pixels[i + 3] = 255;
            }
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)orientation);
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(source, null, metadata, null));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static byte[] Pixels(BitmapSource source)
    {
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        return pixels;
    }
}
