using System.Globalization;
using System.Text;

namespace Songeul.Infrastructure.Ocr;

/// <summary>
/// 제거본 이미지들로 새 PDF를 만든다(쪽마다 JPEG 하나, A4 폭에 맞춘 쪽 크기). 원본 PDF의 내용·메타데이터는 쓰지 않는다.
/// </summary>
public static class RedactedPdfWriter
{
    private const double PageWidthPt = 595.28; // A4 폭

    public static void Write(IReadOnlyList<string> redactedImages, string outPath)
    {
        if (redactedImages.Count == 0) throw new ArgumentException("PDF에 넣을 쪽이 없습니다.", nameof(redactedImages));
        var pages = redactedImages.Select(p => Redactor.ToJpeg(p)).ToList();

        using var ms = new MemoryStream();
        var offsets = new List<long>();
        void Text(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b); }
        void BeginObj() { offsets.Add(ms.Position); Text($"{offsets.Count} 0 obj\n"); }

        Text("%PDF-1.4\n%");
        ms.Write([0xE2, 0xE3, 0xCF, 0xD3, 0x0A]);
        // 1: catalog, 2: pages, 그다음 쪽마다 page / image / content 세 객체
        var kids = string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{3 + i * 3} 0 R"));
        BeginObj(); Text("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        BeginObj(); Text($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>\nendobj\n");
        for (var i = 0; i < pages.Count; i++)
        {
            var (jpeg, w, h) = pages[i];
            var pageH = PageWidthPt * h / w;
            var pw = F(PageWidthPt);
            var ph = F(pageH);
            var pageObj = 3 + i * 3;
            BeginObj();
            Text($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pw} {ph}] /Resources << /XObject << /Im0 {pageObj + 1} 0 R >> >> /Contents {pageObj + 2} 0 R >>\nendobj\n");
            BeginObj();
            Text($"<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
            ms.Write(jpeg);
            Text("\nendstream\nendobj\n");
            var content = $"q {pw} 0 0 {ph} 0 0 cm /Im0 Do Q";
            BeginObj();
            Text($"<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n");
        }
        var xref = ms.Position;
        Text($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) Text($"{o.ToString("0000000000", CultureInfo.InvariantCulture)} 00000 n \n");
        Text($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllBytes(outPath, ms.ToArray());
    }

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}
