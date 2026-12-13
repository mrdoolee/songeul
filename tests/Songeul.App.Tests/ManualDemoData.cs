using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Tests.Recognition;
using Songeul.Infrastructure.Tests.Xlsx;

namespace Songeul.App.Tests;

/// <summary>
/// 사용법 영상에 쓰는 가상 자료. 종단 검증과 같은 가상 학생 4명의 3쪽 학습지다.
/// 박가상(2103)은 2쪽을 빠뜨려 묶음 PDF가 11쪽이고, 그 쪽은 따로 JPG로 둔다.
/// </summary>
internal static class ManualDemoData
{
    public const string RosterFile = "명단.xlsx";
    public const string BundleFile = "식물관찰-묶음.pdf";
    public const string LatePageFile = "박가상-2쪽.jpg";

    public static void Write(string dir)
    {
        // 이 생성기가 만드는 것(세 파일과 pages 폴더) 말고 다른 것이 있는 폴더에는 쓰지 않는다. 잘못된 경로를 줘도 남의 파일을 덮거나 지우지 않게.
        if (Directory.Exists(dir))
        {
            var ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { RosterFile, BundleFile, LatePageFile, "pages" };
            var foreign = Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).Where(n => !ours.Contains(n!)).ToList();
            if (foreign.Count > 0)
                throw new InvalidOperationException($"데모 자료 폴더에 다른 파일이 있어 쓰지 않습니다: {string.Join(", ", foreign)}");
        }
        Directory.CreateDirectory(dir);
        var students = LiveEndToEndTests.Students;

        var rows = new List<object?[]> { new object?[] { "학년", "반", "번호", "이름" } };
        rows.AddRange(students.Select(s => new object?[] { 2, 1, s.No, new Inline(s.Name) }));
        using (var xlsx = new XlsxBuilder().Sheet("명단", [.. rows]).Build())
            File.WriteAllBytes(Path.Combine(dir, RosterFile), xlsx.ToArray());

        var pages = Path.Combine(dir, "pages");
        if (Directory.Exists(pages)) Directory.Delete(pages, recursive: true);
        var pngs = new List<string>();
        foreach (var s in students)
        {
            var sheet = LiveEndToEndTests.Sheet(s);
            for (var p = 0; p < sheet.Length; p++)
            {
                if (s.Number == "2103" && p == 1)
                {
                    SyntheticText.Page(Path.Combine(dir, LatePageFile), sheet[p]);
                    continue;
                }
                var png = Path.Combine(pages, $"{s.Number}-{p + 1}.png");
                SyntheticText.Page(png, sheet[p]);
                pngs.Add(png);
            }
        }
        RedactedPdfWriter.Write(pngs, Path.Combine(dir, BundleFile));
    }
}
