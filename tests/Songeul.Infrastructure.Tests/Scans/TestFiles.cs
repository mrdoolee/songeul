using System.Globalization;
using System.Text;

namespace Songeul.Infrastructure.Tests.Scans;

/// <summary>테스트용 합성 파일. 실제 학생 자료를 쓰지 않는다.</summary>
public static class TestFiles
{
    /// <summary>JPEG 시그니처로 시작하는 작은 파일. 가져오기는 복사만 하므로 디코딩하지 않는다.</summary>
    public static void Jpg(string path, byte marker = 1)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, marker, 0xFF, 0xD9]);
    }

    /// <summary>쪽마다 다른 색 사각형이 있는 A4 PDF를 만든다. 쪽 크기 595×842pt.</summary>
    public static void Pdf(string path, int pages)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var objects = new List<string>();
        // 1: catalog, 2: pages, then per page: page obj, content obj
        var kids = new StringBuilder();
        for (var i = 0; i < pages; i++) kids.Append(CultureInfo.InvariantCulture, $"{3 + i * 2} 0 R ");
        objects.Add("<< /Type /Catalog /Pages 2 0 R >>");
        objects.Add($"<< /Type /Pages /Kids [{kids.ToString().Trim()}] /Count {pages} >>");
        for (var i = 0; i < pages; i++)
        {
            var content = string.Create(CultureInfo.InvariantCulture, $"{0.2 * (i + 1):0.0} 0 0 rg 50 {700 - i * 100} 200 80 re f");
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {4 + i * 2} 0 R /Resources << >> >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }

        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append(CultureInfo.InvariantCulture, $"{o:D10} 00000 n \n");
        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(sb.ToString()));
    }
}
