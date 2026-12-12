using Songeul.Core.Assignments;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Songeul.Infrastructure.Recognition;

/// <summary>쪽 이미지에서 식별 칸을 잘라 인식기에 넣을 한 줄 이미지로 정리한다.</summary>
public static class FieldImageCropper
{
    private const byte InkThreshold = 140;
    private const double LineRatio = 0.6;
    private const int Padding = 4;
    private const int LineMargin = 2;
    private const int MinInkPixels = 20;

    /// <summary>비율 영역을 잘라 회색조로 돌려준다(Windows.Graphics.Imaging).</summary>
    public static GrayImage Crop(string imagePath, NormalizedRect rect)
        => CropAsync(Path.GetFullPath(imagePath), rect).GetAwaiter().GetResult();

    private static async Task<GrayImage> CropAsync(string path, NormalizedRect rect)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
        using IRandomAccessStream stream = await file.OpenReadAsync().AsTask().ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);
        var w = decoder.OrientedPixelWidth;
        var h = decoder.OrientedPixelHeight;
        var x = (uint)Math.Clamp(Math.Round(rect.X * w), 0, w - 1);
        var y = (uint)Math.Clamp(Math.Round(rect.Y * h), 0, h - 1);
        var cw = (uint)Math.Clamp(Math.Round(rect.Width * w), 1, w - x);
        var ch = (uint)Math.Clamp(Math.Round(rect.Height * h), 1, h - y);
        var transform = new BitmapTransform { Bounds = new BitmapBounds { X = x, Y = y, Width = cw, Height = ch } };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask().ConfigureAwait(false);
        var bgra = data.DetachPixelData();
        var gray = new byte[cw * ch];
        for (var i = 0; i < gray.Length; i++)
            gray[i] = (byte)((bgra[i * 4] * 29 + bgra[i * 4 + 1] * 150 + bgra[i * 4 + 2] * 77) >> 8);
        return new GrayImage((int)cw, (int)ch, gray);
    }

    /// <summary>
    /// 쪽 전체를 한 번만 디코딩해 화면 표시용 회색조로 돌려준다(EXIF 방향 반영, 너비가 maxWidth를 넘으면 줄인다).
    /// 같은 쪽의 여러 칸은 이 이미지에서 잘라 보이면 쪽마다 디코딩을 반복하지 않는다.
    /// </summary>
    public static GrayImage DecodeForDisplay(string imagePath, int maxWidth)
        => DecodeForDisplayAsync(Path.GetFullPath(imagePath), maxWidth).GetAwaiter().GetResult();

    private static async Task<GrayImage> DecodeForDisplayAsync(string path, int maxWidth)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
        using IRandomAccessStream stream = await file.OpenReadAsync().AsTask().ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);
        var w = decoder.OrientedPixelWidth;
        var h = decoder.OrientedPixelHeight;
        var scale = Math.Min(1.0, maxWidth / (double)w);
        var sw = (uint)Math.Max(1, Math.Round(w * scale));
        var sh = (uint)Math.Max(1, Math.Round(h * scale));
        // 크기 조정은 회전 전에 적용되므로 90° 회전 사진은 가로·세로를 바꿔 지정한다.
        var turned = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var transform = new BitmapTransform
        {
            ScaledWidth = turned ? sh : sw,
            ScaledHeight = turned ? sw : sh,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask().ConfigureAwait(false);
        var bgra = data.DetachPixelData();
        var count = bgra.Length / 4;
        var gray = new byte[count];
        for (var i = 0; i < count; i++)
            gray[i] = (byte)((bgra[i * 4] * 29 + bgra[i * 4 + 1] * 150 + bgra[i * 4 + 2] * 77) >> 8);
        return new GrayImage((int)sw, count / (int)sw, gray);
    }

    /// <summary>표시용 쪽 이미지에서 비율 영역을 자른다.</summary>
    public static GrayImage CropRect(GrayImage page, NormalizedRect rect)
    {
        var x = (int)Math.Clamp(Math.Round(rect.X * page.Width), 0, page.Width - 1);
        var y = (int)Math.Clamp(Math.Round(rect.Y * page.Height), 0, page.Height - 1);
        var cw = (int)Math.Clamp(Math.Round(rect.Width * page.Width), 1, page.Width - x);
        var ch = (int)Math.Clamp(Math.Round(rect.Height * page.Height), 1, page.Height - y);
        return page.Crop(x, y, cw, ch);
    }

    /// <summary>
    /// 표 선(어두운 픽셀이 60% 넘는 행·열)을 지우고 잉크 경계로 다듬은 뒤 위아래 여백을 붙인다.
    /// 잉크가 없으면 흰 이미지.
    /// </summary>
    public static GrayImage Clean(GrayImage field)
    {
        var pixels = RemoveRuleLines(field);
        int w = field.Width, h = field.Height;

        // 점 몇 개뿐인 얼룩은 빈 칸으로 본다.
        if (pixels.Count(p => p < InkThreshold) < MinInkPixels) return GrayImage.White(Math.Max(1, w), TextLineRecognizer.InputHeight);

        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (pixels[y * w + x] >= InkThreshold) continue;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        if (maxX < 0) return GrayImage.White(Math.Max(1, w), TextLineRecognizer.InputHeight);

        var cropped = new GrayImage(w, h, pixels).Crop(minX, minY, maxX - minX + 1, maxY - minY + 1);
        int pw = cropped.Width + Padding * 2, ph = cropped.Height + Padding * 2;
        var padded = Enumerable.Repeat((byte)255, pw * ph).ToArray();
        for (var y = 0; y < cropped.Height; y++)
            Array.Copy(cropped.Pixels, y * cropped.Width, padded, (y + Padding) * pw + Padding, cropped.Width);
        return new GrayImage(pw, ph, padded);
    }

    /// <summary>표 선(어두운 픽셀이 60% 넘는 행·열)과 그 바로 옆(안티에일리어싱 잔여)을 흰색으로 지운 픽셀.</summary>
    public static byte[] RemoveRuleLines(GrayImage field)
    {
        var pixels = (byte[])field.Pixels.Clone();
        int w = field.Width, h = field.Height;
        var lineRows = Enumerable.Range(0, h).Where(y => Enumerable.Range(0, w).Count(x => pixels[y * w + x] < InkThreshold) > w * LineRatio).ToList();
        var lineCols = Enumerable.Range(0, w).Where(x => Enumerable.Range(0, h).Count(y => pixels[y * w + x] < InkThreshold) > h * LineRatio).ToList();
        foreach (var row in lineRows)
            for (var y = Math.Max(0, row - LineMargin); y <= Math.Min(h - 1, row + LineMargin); y++)
                for (var x = 0; x < w; x++) pixels[y * w + x] = 255;
        foreach (var col in lineCols)
            for (var x = Math.Max(0, col - LineMargin); x <= Math.Min(w - 1, col + LineMargin); x++)
                for (var y = 0; y < h; y++) pixels[y * w + x] = 255;
        return pixels;
    }

    /// <summary>인식기 입력 높이로 비율 유지 리사이즈(최대 너비 제한).</summary>
    public static GrayImage ToLine(GrayImage cleaned)
    {
        var width = Math.Clamp((int)Math.Round(cleaned.Width * (double)TextLineRecognizer.InputHeight / cleaned.Height), 8, TextLineRecognizer.MaxWidth);
        return cleaned.Resize(width, TextLineRecognizer.InputHeight);
    }
}
