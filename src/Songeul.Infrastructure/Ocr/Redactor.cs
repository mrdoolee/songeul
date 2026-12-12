using Songeul.Core.Assignments;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Songeul.Infrastructure.Ocr;

/// <summary>
/// 외부 OCR에 보낼 개인정보 제거본을 만든다. EXIF 방향을 반영해 디코드(식별 칸 자르기와 같은 좌표계)하고,
/// 지울 영역을 흰색으로 채운 뒤 메타데이터 없는 PNG로 다시 인코딩한다.
/// </summary>
public static class Redactor
{
    public static void Redact(string imagePath, IEnumerable<NormalizedRect> rects, string outPath)
        => RedactAsync(Path.GetFullPath(imagePath), rects.ToList(), Path.GetFullPath(outPath)).GetAwaiter().GetResult();

    private static async Task RedactAsync(string path, List<NormalizedRect> rects, string outPath)
    {
        var (w, h, bgra) = await DecodeAsync(path).ConfigureAwait(false);
        foreach (var r in rects)
        {
            var x0 = (int)Math.Clamp(Math.Floor(r.X * w), 0, w);
            var y0 = (int)Math.Clamp(Math.Floor(r.Y * h), 0, h);
            var x1 = (int)Math.Clamp(Math.Ceiling((r.X + r.Width) * w), 0, w);
            var y1 = (int)Math.Clamp(Math.Ceiling((r.Y + r.Height) * h), 0, h);
            for (var y = y0; y < y1; y++)
                Array.Fill(bgra, (byte)255, (y * w + x0) * 4, (x1 - x0) * 4);
        }
        var png = await EncodeAsync(BitmapEncoder.PngEncoderId, (uint)w, (uint)h, bgra).ConfigureAwait(false);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        var temp = outPath + ".tmp";
        await File.WriteAllBytesAsync(temp, png).ConfigureAwait(false);
        File.Move(temp, outPath, overwrite: true);
    }

    /// <summary>제거본 PNG에서 비율 영역만 잘라 PNG 바이트로 돌려준다(박스 재인식).</summary>
    public static byte[] CropPng(string pngPath, NormalizedRect rect)
        => CropAsync(Path.GetFullPath(pngPath), rect).GetAwaiter().GetResult();

    private static async Task<byte[]> CropAsync(string path, NormalizedRect rect)
    {
        var (w, h, bgra) = await DecodeAsync(path).ConfigureAwait(false);
        var x0 = (int)Math.Clamp(Math.Floor(rect.X * w), 0, w - 1);
        var y0 = (int)Math.Clamp(Math.Floor(rect.Y * h), 0, h - 1);
        var cw = (int)Math.Clamp(Math.Ceiling(rect.Width * w), 1, w - x0);
        var ch = (int)Math.Clamp(Math.Ceiling(rect.Height * h), 1, h - y0);
        var crop = new byte[cw * ch * 4];
        for (var y = 0; y < ch; y++)
            Array.Copy(bgra, ((y0 + y) * w + x0) * 4, crop, y * cw * 4, cw * 4);
        return await EncodeAsync(BitmapEncoder.PngEncoderId, (uint)cw, (uint)ch, crop).ConfigureAwait(false);
    }

    /// <summary>PNG를 JPEG 바이트로 다시 인코딩한다(재생성 PDF용). 크기도 돌려준다.</summary>
    public static (byte[] Jpeg, int Width, int Height) ToJpeg(string imagePath, double quality = 0.9)
        => ToJpegAsync(Path.GetFullPath(imagePath), quality).GetAwaiter().GetResult();

    private static async Task<(byte[], int, int)> ToJpegAsync(string path, double quality)
    {
        var (w, h, bgra) = await DecodeAsync(path).ConfigureAwait(false);
        var options = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(quality, Windows.Foundation.PropertyType.Single) } };
        var jpeg = await EncodeAsync(BitmapEncoder.JpegEncoderId, (uint)w, (uint)h, bgra, options).ConfigureAwait(false);
        return (jpeg, w, h);
    }

    /// <summary>EXIF 방향을 반영해 BGRA 픽셀로 읽는다(화면 표시·영역 좌표용).</summary>
    public static (int Width, int Height, byte[] Bgra) DecodeUpright(string path)
        => DecodeAsync(Path.GetFullPath(path)).GetAwaiter().GetResult();

    internal static async Task<(int Width, int Height, byte[] Bgra)> DecodeAsync(string path)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask().ConfigureAwait(false);
        using IRandomAccessStream stream = await file.OpenReadAsync().AsTask().ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(),
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage).AsTask().ConfigureAwait(false);
        return ((int)decoder.OrientedPixelWidth, (int)decoder.OrientedPixelHeight, data.DetachPixelData());
    }

    private static async Task<byte[]> EncodeAsync(Guid encoderId, uint w, uint h, byte[] bgra, BitmapPropertySet? options = null)
    {
        using var output = new InMemoryRandomAccessStream();
        var encoder = options is null
            ? await BitmapEncoder.CreateAsync(encoderId, output).AsTask().ConfigureAwait(false)
            : await BitmapEncoder.CreateAsync(encoderId, output, options).AsTask().ConfigureAwait(false);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, w, h, 96, 96, bgra);
        await encoder.FlushAsync().AsTask().ConfigureAwait(false);
        var bytes = new byte[output.Size];
        output.Seek(0);
        using var reader = new DataReader(output.GetInputStreamAt(0));
        await reader.LoadAsync((uint)output.Size).AsTask().ConfigureAwait(false);
        reader.ReadBytes(bytes);
        return bytes;
    }
}
