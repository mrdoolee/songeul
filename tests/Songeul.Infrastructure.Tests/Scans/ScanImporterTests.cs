using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Tests.Scans;

public sealed class ScanImporterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-scan-{Guid.NewGuid():N}");
    private readonly string _src;
    private readonly AssignmentRepository _repo;
    private readonly ScanImporter _importer;
    private readonly Assignment _a;
    private readonly AssignmentPaths _paths;

    public ScanImporterTests()
    {
        _src = Path.Combine(_dir, "원본 스캔");
        Directory.CreateDirectory(_src);
        var db = new Database(Path.Combine(_dir, "app.db"));
        db.Migrate();
        new RosterRepository(db).AddTerm(new Term(2026, 1));
        _repo = new AssignmentRepository(db);
        _a = new Assignment(Guid.NewGuid(), new Term(2026, 1), "IV-1-3", new DateOnly(2026, 5, 1), ["2-2"], new AssignmentSettings(1, null, []));
        _repo.Create(_a, []);
        _paths = AssignmentFolders.For(Path.Combine(_dir, "work"), _a);
        _importer = new ScanImporter(_repo);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Src(string name) => Path.Combine(_src, name);

    [Fact]
    public void Jpg_is_copied_to_pending_with_sequence_name()
    {
        TestFiles.Jpg(Src("a.jpg"), 7);

        var result = _importer.Import(_a, _paths, [Src("a.jpg")]);

        var page = Assert.Single(result.Imported);
        Assert.Equal(1, page.Sequence);
        Assert.Equal(Path.Combine(_paths.Pending, "0001_a.jpg"), page.WorkingPath);
        Assert.Equal(File.ReadAllBytes(Src("a.jpg")), File.ReadAllBytes(page.WorkingPath));
        Assert.True(File.Exists(Src("a.jpg")));
        Assert.Equal(Path.GetFullPath(Src("a.jpg")), page.SourcePath);
        Assert.Null(page.SourcePageIndex);
        Assert.True(Directory.Exists(_paths.Done));
        Assert.True(Directory.Exists(_paths.Unsorted));
        Assert.Single(_repo.Pages(_a.Id));
    }

    [Fact]
    public void Pdf_pages_rendered_in_order()
    {
        TestFiles.Pdf(Src("묶음.pdf"), 2);

        var result = _importer.Import(_a, _paths, [Src("묶음.pdf")]);

        Assert.Empty(result.Failed);
        Assert.Equal([0, 1], result.Imported.Select(p => p.SourcePageIndex!.Value));
        Assert.Equal([1, 2], result.Imported.Select(p => p.Sequence));
        Assert.Equal(["0001_묶음_p001.png", "0002_묶음_p002.png"], result.Imported.Select(p => Path.GetFileName(p.WorkingPath)));
        foreach (var p in result.Imported)
        {
            var bytes = File.ReadAllBytes(p.WorkingPath);
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], bytes[..4]);
        }
    }

    [Fact]
    public void Pdf_pages_render_at_200_dpi_regardless_of_display_scaling()
    {
        TestFiles.Pdf(Src("a4.pdf"), 1);
        var page = Assert.Single(_importer.Import(_a, _paths, [Src("a4.pdf")]).Imported);

        var bytes = File.ReadAllBytes(page.WorkingPath);
        var width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        var height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        Assert.InRange(width, 1652, 1654);   // 595pt / 72 * 200
        Assert.InRange(height, 2338, 2340);  // 842pt / 72 * 200
    }

    [Fact]
    public void Directory_with_output_name_is_not_overwritten_or_orphaned()
    {
        Directory.CreateDirectory(Path.Combine(_paths.Pending, "0002_묶음_p002.png"));
        TestFiles.Pdf(Src("묶음.pdf"), 3);

        var result = _importer.Import(_a, _paths, [Src("묶음.pdf")]);

        Assert.Empty(result.Failed);
        Assert.Equal(3, result.Imported.Count);
        Assert.Equal("0002_묶음_p002(2).png", Path.GetFileName(result.Imported[1].WorkingPath));
    }

    [Fact]
    public void Failed_save_leaves_no_untracked_copies()
    {
        var ghost = _a with { Id = Guid.NewGuid() }; // DB에 없는 과제 → 쪽 저장 실패
        TestFiles.Pdf(Src("묶음.pdf"), 2);
        TestFiles.Jpg(Src("a.jpg"));

        var result = _importer.Import(ghost, _paths, [Src("묶음.pdf"), Src("a.jpg")]);

        Assert.Equal(2, result.Failed.Count);
        Assert.All(result.Failed, f => Assert.False(string.IsNullOrWhiteSpace(f.Reason)));
        Assert.Empty(Directory.GetFileSystemEntries(_paths.Pending));
    }

    [Fact]
    public async Task Concurrent_imports_get_distinct_sequences()
    {
        var a = Enumerable.Range(0, 15).Select(i => Src($"a{i:00}.jpg")).ToArray();
        var b = Enumerable.Range(0, 15).Select(i => Src($"b{i:00}.jpg")).ToArray();
        foreach (var p in a.Concat(b)) TestFiles.Jpg(p);

        var results = await Task.WhenAll(
            Task.Run(() => _importer.Import(_a, _paths, a)),
            Task.Run(() => new ScanImporter(_repo).Import(_a, _paths, b)));

        Assert.All(results, r => Assert.Empty(r.Failed));
        var seqs = _repo.Pages(_a.Id).Select(p => p.Sequence).ToList();
        Assert.Equal(30, seqs.Distinct().Count());
    }

    [Fact]
    public void Folder_import_sorted_by_name()
    {
        TestFiles.Jpg(Src("b.jpg"));
        TestFiles.Jpg(Src("a.JPG"));
        File.WriteAllText(Src("메모.txt"), "무시");

        var result = _importer.Import(_a, _paths, [_src]);

        Assert.Equal(["a.JPG", "b.jpg"], result.Imported.Select(p => Path.GetFileName(p.SourcePath)));
        Assert.Empty(result.Failed);
    }

    [Fact]
    public void Reimporting_same_source_is_skipped()
    {
        TestFiles.Jpg(Src("a.jpg"));
        _importer.Import(_a, _paths, [Src("a.jpg")]);

        var again = _importer.Import(_a, _paths, [Src("a.jpg")]);

        Assert.Empty(again.Imported);
        Assert.Equal([Path.GetFullPath(Src("a.jpg"))], again.AlreadyImported);
    }

    [Fact]
    public void Force_reimport_imports_again()
    {
        TestFiles.Jpg(Src("a.jpg"));
        _importer.Import(_a, _paths, [Src("a.jpg")]);

        var again = _importer.Import(_a, _paths, [Src("a.jpg")], force: true);

        Assert.Equal(2, Assert.Single(again.Imported).Sequence);
    }

    [Fact]
    public void Odd_file_names_are_copied()
    {
        const string name = "2716_가상 학생_[7-1-1](1).jpg";
        TestFiles.Jpg(Src(name));

        var page = Assert.Single(_importer.Import(_a, _paths, [Src(name)]).Imported);

        Assert.Equal("0001_2716_가상 학생_[7-1-1](1).jpg", Path.GetFileName(page.WorkingPath));
        Assert.True(File.Exists(page.WorkingPath));
    }

    [Fact]
    public void Existing_copy_is_not_overwritten()
    {
        Directory.CreateDirectory(_paths.Pending);
        File.WriteAllText(Path.Combine(_paths.Pending, "0001_a.jpg"), "교사가 둔 파일");
        TestFiles.Jpg(Src("a.jpg"));

        var page = Assert.Single(_importer.Import(_a, _paths, [Src("a.jpg")]).Imported);

        Assert.Equal("0001_a(2).jpg", Path.GetFileName(page.WorkingPath));
        Assert.Equal("교사가 둔 파일", File.ReadAllText(Path.Combine(_paths.Pending, "0001_a.jpg")));
    }

    [Fact]
    public void Broken_file_is_reported_and_others_imported()
    {
        File.WriteAllText(Src("가짜.pdf"), "not a pdf");
        File.WriteAllText(Src("가짜.jpg"), "not a jpg");
        TestFiles.Jpg(Src("ok.jpg"));

        var result = _importer.Import(_a, _paths, [Src("가짜.pdf"), Src("가짜.jpg"), Src("ok.jpg")]);

        Assert.Equal(["ok.jpg"], result.Imported.Select(p => Path.GetFileName(p.SourcePath)));
        Assert.Equal(2, result.Failed.Count);
        Assert.Equal(1, Assert.Single(result.Imported).Sequence);
    }

    [Fact]
    public void Missing_source_is_reported()
    {
        var result = _importer.Import(_a, _paths, [Src("없음.jpg")]);
        Assert.Single(result.Failed);
    }

    [Fact]
    public void Sequence_continues_after_previous_import()
    {
        TestFiles.Jpg(Src("a.jpg"));
        TestFiles.Jpg(Src("b.jpg"));
        _importer.Import(_a, _paths, [Src("a.jpg")]);

        var page = Assert.Single(_importer.Import(_a, _paths, [Src("b.jpg")]).Imported);

        Assert.Equal(2, page.Sequence);
    }

    [Fact]
    public void Starts_submission_flag_round_trips()
    {
        TestFiles.Jpg(Src("a.jpg"));
        var page = Assert.Single(_importer.Import(_a, _paths, [Src("a.jpg")]).Imported);

        _repo.SetStartsSubmission(page.Id, true);

        Assert.True(Assert.Single(_repo.Pages(_a.Id)).StartsSubmission);
    }
}
