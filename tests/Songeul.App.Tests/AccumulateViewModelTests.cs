using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Ocr;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Export;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Scans;

namespace Songeul.App.Tests;

public sealed class AccumulateViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-acc-{Guid.NewGuid():N}");
    private readonly Database _db;
    private readonly FakeDialogs _dialogs = new();
    private readonly Assignment _a;
    private static readonly Term T = new(2026, 1);

    public AccumulateViewModelTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new Database(Path.Combine(_dir, "app.db"));
        _db.Migrate();
        var roster = new RosterRepository(_db);
        roster.AddTerm(T);
        roster.Apply(T, RosterDiff.Compute([], [new IncomingRosterRow(new ValidRosterRow(1, "0107", "가상가", 1, 1, 7, "1-1", false), "1-1")]), RosterApplyOptions.None);
        var assignments = new AssignmentRepository(_db);
        _a = new Assignment(Guid.NewGuid(), T, "IV-1", new DateOnly(2026, 5, 1), ["1-1"],
            new AssignmentSettings(1, null, [], [new QuestionSpec("1", null, "탐구 태도")]));
        assignments.Create(_a, roster.Load(T).Select(s => s.StudentId).ToList());
        var src = Path.Combine(_dir, "src", "a.jpg");
        TestFiles.Jpg(src);
        new ScanImporter(assignments).Import(_a, AssignmentFolders.For(Path.Combine(_dir, "work"), _a), [src]);
        var page = assignments.Pages(_a.Id)[0];
        new LinkRepository(_db).Confirm(_a.Id, page.Id, roster.Load(T)[0].StudentId);
        var ocr = new OcrRepository(_db);
        var run = ocr.CreateRun(_a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), [page.Id]);
        ocr.MarkSending(run.Id, page.Id);
        ocr.SaveSuccess(run.Id, page.Id, new OcrPageResult("전문", [new OcrItem("1", "꼼꼼히 관찰함", false)]), new OcrUsage(null, null, null));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private AccumulateViewModel Vm()
    {
        var assignments = new AssignmentRepository(_db);
        var roster = new RosterRepository(_db);
        var overview = new SubmissionOverview(assignments, new LinkRepository(_db), new OcrRepository(_db), roster, new ReviewRepository(_db));
        return new AccumulateViewModel(assignments, roster, overview, new HwpxExporter(new ProcessRunner(), Path.Combine(_dir, "none.exe")), _dialogs) { Term = T, Assignment = _a };
    }

    [Fact]
    public void Student_timeline_opens_the_original()
    {
        var vm = Vm();
        var e = Assert.Single(vm.Entries);
        Assert.Equal(("탐구 태도", "꼼꼼히 관찰함"), (e.Common, e.Answer));
        vm.OpenOriginalCommand.Execute(null);
        Assert.Single(_dialogs.OpenedFiles);
    }

    [Fact]
    public void Xlsx_exports_are_written()
    {
        var vm = Vm();
        _dialogs.SavePath = Path.Combine(_dir, "a.xlsx");
        vm.ExportAssignmentXlsxCommand.Execute(null);
        Assert.True(File.Exists(_dialogs.SavePath));
        _dialogs.SavePath = Path.Combine(_dir, "c.xlsx");
        vm.ExportCumulativeXlsxCommand.Execute(null);
        Assert.True(File.Exists(_dialogs.SavePath));
        Assert.Null(vm.Problem);
    }

    [Fact]
    public async Task Missing_rhwp_is_reported()
    {
        var vm = Vm();
        _dialogs.SavePath = Path.Combine(_dir, "a.hwpx");
        await vm.ExportAssignmentHwpxCommand.ExecuteAsync(null);
        Assert.Contains("rhwp", vm.Problem);
    }
}
