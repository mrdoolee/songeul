using System.Windows.Media;
using System.Windows.Media.Imaging;
using Songeul.Core.Assignments;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Recognition;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Tests.Recognition;

namespace Songeul.Infrastructure.Tests.Ocr;

public sealed class RedactorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-red-{Guid.NewGuid():N}");

    public RedactorTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly NormalizedRect NameBox = new(0.6, 0.05, 0.3, 0.05);

    private string Page()
    {
        var path = Path.Combine(_dir, "page.png");
        SyntheticText.Page(path, [(0.6, 0.05, 0.3, 0.05, "가상학생", true), (0.1, 0.5, 0.6, 0.05, "답: 산소", false)]);
        return path;
    }

    private static int Ink(GrayImage img) => img.Pixels.Count(p => p < 140);

    [Fact]
    public void Redacted_region_is_white_and_rest_is_kept()
    {
        var src = Page();
        var outPath = Path.Combine(_dir, "out", "abc.png");

        Redactor.Redact(src, [NameBox], outPath);

        Assert.True(Ink(FieldImageCropper.Crop(src, NameBox)) > 100);
        Assert.Equal(0, Ink(FieldImageCropper.Crop(outPath, NameBox)));
        var answer = new NormalizedRect(0.1, 0.5, 0.6, 0.05);
        Assert.Equal(Ink(FieldImageCropper.Crop(src, answer)), Ink(FieldImageCropper.Crop(outPath, answer)));
    }

    [Fact]
    public void Output_png_has_no_text_or_exif_chunks()
    {
        var outPath = Path.Combine(_dir, "abc.png");
        Redactor.Redact(Page(), [NameBox], outPath);
        var bytes = File.ReadAllBytes(outPath);
        var chunks = new List<string>();
        for (var i = 8; i + 8 <= bytes.Length;)
        {
            var len = (bytes[i] << 24) | (bytes[i + 1] << 16) | (bytes[i + 2] << 8) | bytes[i + 3];
            chunks.Add(System.Text.Encoding.ASCII.GetString(bytes, i + 4, 4));
            i += 12 + len;
        }
        Assert.Contains("IDAT", chunks);
        Assert.DoesNotContain(chunks, c => c is "tEXt" or "iTXt" or "zTXt" or "eXIf" or "tIME");
    }

    [Fact]
    public void Exif_rotated_scan_uses_upright_coordinates()
    {
        // 2000×1500 저장, EXIF 6 → 똑바로 보면 1500×2000. 위쪽 띠를 지우면 똑바른 좌표의 위쪽이 흰색이어야 한다.
        var path = Path.Combine(_dir, "rot.jpg");
        var pixels = Enumerable.Repeat((byte)30, 2000 * 1500).ToArray();
        var bitmap = BitmapSource.Create(2000, 1500, 96, 96, PixelFormats.Gray8, null, pixels, 2000);
        var metadata = new BitmapMetadata("jpg");
        metadata.SetQuery("/app1/ifd/{ushort=274}", (ushort)6);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap, null, metadata, null));
        using (var f = File.Create(path)) encoder.Save(f);

        var outPath = Path.Combine(_dir, "rot.png");
        var top = new NormalizedRect(0, 0, 1, 0.25);
        Redactor.Redact(path, [top], outPath);

        var upright = FieldImageCropper.Crop(outPath, new NormalizedRect(0, 0, 1, 1));
        Assert.Equal((1500, 2000), (upright.Width, upright.Height));
        Assert.Equal(0, Ink(FieldImageCropper.Crop(outPath, new NormalizedRect(0.01, 0.01, 0.98, 0.23))));
        Assert.True(Ink(FieldImageCropper.Crop(outPath, new NormalizedRect(0.01, 0.3, 0.98, 0.6))) > 1000);
    }

    [Fact]
    public void Crop_png_returns_only_the_box()
    {
        var outPath = Path.Combine(_dir, "abc.png");
        Redactor.Redact(Page(), [], outPath);
        var png = Redactor.CropPng(outPath, new NormalizedRect(0.1, 0.5, 0.5, 0.1));
        var decoder = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Assert.Equal(620, decoder.Frames[0].PixelWidth);
        Assert.Equal(176, decoder.Frames[0].PixelHeight);
    }

    [Fact]
    public void Redacted_pdf_has_one_page_per_image_and_renders()
    {
        var a = Path.Combine(_dir, "a.png");
        var b = Path.Combine(_dir, "b.png");
        Redactor.Redact(Page(), [NameBox], a);
        Redactor.Redact(Page(), [NameBox], b);
        var pdf = Path.Combine(_dir, "out.pdf");

        RedactedPdfWriter.Write([a, b], pdf);

        Assert.StartsWith("%PDF-1.4", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 8));
        var rendered = PdfPageRenderer.RenderToPng(pdf, Path.Combine(_dir, "r{0}.png"), dpi: 72);
        Assert.Equal(2, rendered.Count);
        Assert.Equal(0, Ink(FieldImageCropper.Crop(rendered[0], new NormalizedRect(0.62, 0.06, 0.26, 0.03))));
    }
}
