using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Songeul.Infrastructure.Xlsx;

namespace Songeul.App.Tests;

/// <summary>
/// 사용법 영상용 가상 자료를 만든다. SONGEUL_DEMO_OUT이 있을 때만 그 폴더에 쓴다(평소에는 아무것도 하지 않는다).
/// </summary>
public sealed class ManualDemoDataTests
{
    private static readonly string? Out = Environment.GetEnvironmentVariable("SONGEUL_DEMO_OUT");

    [Fact]
    public void Writes_demo_roster_bundle_and_late_page()
    {
        if (Out is not string dir) return;

        ManualDemoData.Write(dir);

        var roster = Path.Combine(dir, ManualDemoData.RosterFile);
        var bundle = Path.Combine(dir, ManualDemoData.BundleFile);
        var late = Path.Combine(dir, ManualDemoData.LatePageFile);
        Assert.True(File.Exists(roster));
        Assert.True(File.Exists(bundle));
        Assert.True(File.Exists(late));

        using (var x = File.OpenRead(roster))
        {
            var sheet = RosterXlsxReader.Read(x);
            Assert.Empty(sheet.MissingRequiredHeaders);
            Assert.Equal(["김가상", "이가상", "박가상", "최가상"], sheet.Rows.Select(r => r.Name));
        }
        Assert.Equal(11, PdfPageCount(bundle));
    }

    [Fact]
    public void Refuses_a_folder_that_holds_other_files()
    {
        var dir = Path.Combine(Path.GetTempPath(), "songeul-demo-guard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var other = Path.Combine(dir, "교사 자료.xlsx");
            File.WriteAllText(other, "keep");

            Assert.Throws<InvalidOperationException>(() => ManualDemoData.Write(dir));
            Assert.Equal("keep", File.ReadAllText(other));
            Assert.False(File.Exists(Path.Combine(dir, ManualDemoData.RosterFile)));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static int PdfPageCount(string path)
    {
        var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
        return System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page(?!s)").Count;
    }
}
