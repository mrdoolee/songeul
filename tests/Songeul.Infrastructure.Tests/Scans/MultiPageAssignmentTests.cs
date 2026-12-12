using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Ocr;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Tests.Scans;

/// <summary>학생당 3쪽 이상 과제: 가져오기 → 묶기 → 쪽별 개인정보 제거 → 쪽별 OCR 지시문이 셋째 쪽 뒤에서도 맞는다.</summary>
public sealed class MultiPageAssignmentTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-multipage-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Three_page_assignment_imports_groups_and_redacts_the_third_page()
    {
        Directory.CreateDirectory(_dir);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        new RosterRepository(db).AddTerm(new Term(2026, 2));
        var repo = new AssignmentRepository(db);
        // 셋째 쪽(0부터 2)에만 개인정보 영역과 문항 자리가 있다. 합성 PDF의 셋째 쪽 색 사각형을 덮는 자리.
        var privacy = new Region(RegionKind.Privacy, 2, new NormalizedRect(0.05, 0.28, 0.45, 0.17));
        var questions = new[]
        {
            new QuestionSpec("첫 문항", null, Area: new QuestionArea(0, new NormalizedRect(0.05, 0.05, 0.9, 0.2))),
            new QuestionSpec("셋째 쪽 문항", null, Area: new QuestionArea(2, new NormalizedRect(0.05, 0.5, 0.9, 0.3))),
        };
        var a = new Assignment(Guid.NewGuid(), new Term(2026, 2), "세 쪽 과제", new DateOnly(2026, 9, 1), ["2-1"],
            new AssignmentSettings(3, null, [privacy], questions));
        repo.Create(a, []);
        var pdf = Path.Combine(_dir, "bundle.pdf");
        TestFiles.Pdf(pdf, 7);   // 3쪽 + 3쪽 + 빠진 쪽이 있는 1쪽
        var paths = AssignmentFolders.For(Path.Combine(_dir, "work"), a);
        new ScanImporter(repo).Import(a, paths, [pdf]);

        var groups = PageGrouper.Group(repo.Pages(a.Id), a.Settings.PagesPerSubmission);
        Assert.Equal([3, 3, 1], groups.Select(g => g.Pages.Count));
        Assert.Null(groups[0].Warning);
        Assert.Null(groups[1].Warning);
        Assert.Equal(PageGrouper.MissingPagesWarning, groups[2].Warning);

        var redactions = new RedactionService(new OcrRepository(db));
        var third = redactions.Prepare(a, paths, groups[0].Pages[2], 2);
        var first = redactions.Prepare(a, paths, groups[0].Pages[0], 0);
        Assert.Equal([privacy.Rect], third.AppliedRects);
        Assert.Empty(first.AppliedRects);

        // 셋째 쪽 색 사각형 자리: 원본은 색이 있고 제거본은 흰색
        static (byte B, byte G, byte R) At(string path, double x, double y)
        {
            var (w, h, bgra) = Redactor.DecodeUpright(path);
            var i = ((int)(y * h) * w + (int)(x * w)) * 4;
            return (bgra[i], bgra[i + 1], bgra[i + 2]);
        }
        Assert.NotEqual((255, 255, 255), At(groups[0].Pages[2].WorkingPath, 0.25, 0.36));
        Assert.Equal((255, 255, 255), At(third.RedactedPath!, 0.25, 0.36));

        // OCR 지시문: 그 쪽에 자리를 정한 문항만 간다.
        var onThird = OcrSchema.Instruction(a.Settings.Questions, false, 2);
        Assert.Contains("셋째 쪽 문항", onThird);
        Assert.DoesNotContain("첫 문항", onThird);
        Assert.DoesNotContain("셋째 쪽 문항", OcrSchema.Instruction(a.Settings.Questions, false, 1));
    }
}
