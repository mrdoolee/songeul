using System.Buffers.Binary;
using System.Globalization;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Songeul.Infrastructure.Scans;

/// <summary>Windows 내장 PDF 렌더러(Windows.Data.Pdf)로 쪽을 PNG로 만든다.</summary>
public static class PdfPageRenderer
{
    /// <summary>
    /// 모든 쪽을 원래 순서대로 렌더링한다. outputPathPattern의 {0}에 0부터 쪽 번호가 들어간다.
    /// 반환은 만든 파일 경로(쪽 순서).
    /// </summary>
    public static IReadOnlyList<string> RenderToPng(string pdfPath, string outputPathPattern, int dpi = 200)
        => RenderAsync(Path.GetFullPath(pdfPath), outputPathPattern, dpi).GetAwaiter().GetResult();

    private static async Task<IReadOnlyList<string>> RenderAsync(string pdfPath, string pattern, int dpi)
    {
        var file = await StorageFile.GetFileFromPathAsync(pdfPath).AsTask().ConfigureAwait(false);
        var doc = await PdfDocument.LoadFromFileAsync(file).AsTask().ConfigureAwait(false);
        var outputs = new List<string>();
        double? displayScale = null;
        for (uint i = 0; i < doc.PageCount; i++)
        {
            using var page = doc.GetPage(i);
            // page.Size는 DIP(1/96인치). 원하는 픽셀 크기 = DIP / 96 * dpi.
            var wantW = (uint)Math.Round(page.Size.Width / 96.0 * dpi);
            var wantH = (uint)Math.Round(page.Size.Height / 96.0 * dpi);

            // 렌더러는 지정 크기에 화면 배율을 곱해 내놓는다. 첫 쪽에서 배율을 재고 보정한다.
            var scale = displayScale ?? 1.0;
            var png = await RenderPage(page, (uint)Math.Round(wantW / scale), (uint)Math.Round(wantH / scale)).ConfigureAwait(false);
            if (displayScale is null)
            {
                var (actualW, _) = PngSize(png);
                displayScale = actualW / (double)Math.Max(1, (uint)Math.Round(wantW / scale));
                if (Math.Abs(displayScale.Value - 1.0) > 0.005)
                    png = await RenderPage(page, (uint)Math.Round(wantW / displayScale.Value), (uint)Math.Round(wantH / displayScale.Value)).ConfigureAwait(false);
            }

            var path = string.Format(CultureInfo.InvariantCulture, pattern, i);
            await File.WriteAllBytesAsync(path, png).ConfigureAwait(false);
            outputs.Add(path);
        }
        return outputs;
    }

    private static async Task<byte[]> RenderPage(PdfPage page, uint width, uint height)
    {
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = Math.Max(1, width),
            DestinationHeight = Math.Max(1, height),
            BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId,
        };
        using var memory = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(memory, options).AsTask().ConfigureAwait(false);
        memory.Seek(0);
        using var buffer = new MemoryStream();
        await using (var input = memory.AsStreamForRead())
            await input.CopyToAsync(buffer).ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>PNG IHDR의 너비·높이.</summary>
    public static (int Width, int Height) PngSize(ReadOnlySpan<byte> png)
        => png.Length < 24
            ? throw new InvalidDataException("PNG가 아닙니다.")
            : (BinaryPrimitives.ReadInt32BigEndian(png[16..20]), BinaryPrimitives.ReadInt32BigEndian(png[20..24]));
}
