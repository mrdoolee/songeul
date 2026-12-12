using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.App.Services;
using Songeul.Core.Assignments;
using Songeul.Infrastructure.Recognition;

namespace Songeul.App.Tests;

[Collection("Wpf")]
public sealed class ScanImageCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-fcc-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    /// <summary>EXIF 방향 6(90° 회전)인 2000×1500 JPEG. 똑바로 보면 1500×2000.</summary>
    private string RotatedJpeg()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "rotated.jpg");
        var pixels = Enumerable.Repeat((byte)200, 2000 * 1500).ToArray();
        var bitmap = BitmapSource.Create(2000, 1500, 96, 96, PixelFormats.Gray8, null, pixels, 2000);
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap, null, metadata, null));
        using var file = File.Create(path);
        encoder.Save(file);
        return path;
    }

    [Fact]
    public void Display_decode_respects_exif_rotation_and_shrinks_once()
    {
        var path = RotatedJpeg();

        var page = FieldImageCropper.DecodeForDisplay(path, 1000);

        Assert.Equal((1000, 1333), (page.Width, page.Height));
    }

    [Fact]
    public async Task Cached_crop_covers_the_same_area_as_the_ocr_crop()
    {
        var path = RotatedJpeg();
        var rect = new NormalizedRect(0.1, 0.1, 0.68, 0.085);
        var ocr = FieldImageCropper.Crop(path, rect);
        var cache = new ScanImageCache(decodeWidth: 750);

        var crop = (await cache.CropAsync(path, rect))!;

        // 쪽을 절반(1500→750)으로 줄여 디코딩했으므로 같은 영역이 절반 크기로 잘린다.
        Assert.Equal(1020, ocr.Width);
        Assert.Equal(ocr.Width / 2.0, crop.PixelWidth, 1.0);
        Assert.Equal(ocr.Height / 2.0, crop.PixelHeight, 1.0);
        Assert.True(cache.TryGetCrop(path, rect, out var again));
        Assert.Same(crop, again);
        Assert.True(crop.IsFrozen);
    }

    [Fact]
    public async Task Rewritten_file_at_same_path_is_decoded_again()
    {
        var path = RotatedJpeg();
        var rect = new NormalizedRect(0, 0, 1, 1);
        var cache = new ScanImageCache(decodeWidth: 400);
        var first = (await cache.CropAsync(path, rect))!;

        // 같은 경로에 다른 크기의 그림을 새로 쓴다(과제를 지우고 같은 이름으로 다시 만든 경우)
        var pixels = Enumerable.Repeat((byte)10, 300 * 300).ToArray();
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(300, 300, 96, 96, PixelFormats.Gray8, null, pixels, 300)));
        using (var file = File.Create(path)) encoder.Save(file);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(5));

        var second = (await cache.CropAsync(path, rect))!;

        Assert.NotSame(first, second);
        Assert.Equal(300, second.PixelHeight);
    }
}
