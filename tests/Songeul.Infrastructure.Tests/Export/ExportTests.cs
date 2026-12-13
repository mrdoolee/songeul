using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Ocr;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Export;
using Songeul.Infrastructure.Ocr.Engines;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Scans;
using Songeul.Infrastructure.Xlsx;

namespace Songeul.Infrastructure.Tests.Export;

public sealed class ExportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-exp-{Guid.NewGuid():N}");
    private readonly Database _db;
    private readonly AssignmentRepository _assignments;
    private readonly RosterRepository _roster;
    private readonly LinkRepository _links;
    private readonly OcrRepository _ocr;
    private readonly ReviewRepository _reviews;
    private readonly SubmissionOverview _overview;
    private static readonly Term T = new(2026, 1);

    public ExportTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new Database(Path.Combine(_dir, "app.db"));
        _db.Migrate();
        _roster = new RosterRepository(_db);
        _roster.AddTerm(T);
        IncomingRosterRow Row(string sn, string name, int n) => new(new ValidRosterRow(1, sn, name, 1, 1, n, "1-1", false), "1-1");
        _roster.Apply(T, RosterDiff.Compute([], [Row("0107", "가상가", 7), Row("01008", "가상나", 8), Row("0109", "가상다", 9)]), RosterApplyOptions.None);
        _assignments = new AssignmentRepository(_db);
        _links = new LinkRepository(_db);
        _ocr = new OcrRepository(_db);
        _reviews = new ReviewRepository(_db);
        _overview = new SubmissionOverview(_assignments, _links, _ocr, _roster, _reviews);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private RosterEntry S(string sn) => _roster.Load(T).Single(s => s.StudentNumber == sn);

    /// <summary>과제를 만들고 쪽 하나씩 가져와 학생 연결·OCR 결과를 채운다.</summary>
    private Assignment Make(string name, DateOnly on, params (string Sn, string A1, string A2)[] answers)
    {
        var a = new Assignment(Guid.NewGuid(), T, name, on, ["1-1"],
            new AssignmentSettings(1, null, [], [new QuestionSpec("1", null, "탐구 태도"), new QuestionSpec("2", null)]));
        _assignments.Create(a, _roster.Load(T).Select(s => s.StudentId).ToList());
        var sources = answers.Select((x, i) => { var p = Path.Combine(_dir, "src", name, $"{i}.jpg"); TestFiles.Jpg(p); return p; }).ToList();
        new ScanImporter(_assignments).Import(a, AssignmentFolders.For(Path.Combine(_dir, "work"), a), sources);
        var pages = _assignments.Pages(a.Id);
        var run = _ocr.CreateRun(a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), pages.Select(p => p.Id).ToList());
        for (var i = 0; i < answers.Length; i++)
        {
            _links.Confirm(a.Id, pages[i].Id, S(answers[i].Sn).StudentId);
            _ocr.MarkSending(run.Id, pages[i].Id);
            _ocr.SaveSuccess(run.Id, pages[i].Id, new OcrPageResult($"전문 {i}\n둘째 줄", [new OcrItem("1", answers[i].A1, false), new OcrItem("2", answers[i].A2, false)]), new OcrUsage(null, null, null));
        }
        return a;
    }

    [Fact]
    public void Assignment_table_has_row_per_target_with_status_edits_and_text_ids()
    {
        var a = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "산소\n수소", "0012"), ("01008", "헬륨", ""));
        var page = _assignments.Pages(a.Id)[1];
        _reviews.Save(page.Id, "1", "네온(교사 수정)");

        var t = ResultExport.AssignmentTable(a, _roster.Load(T), _overview.Load(a));

        Assert.Equal(["학번", "이름", "학급", "제출 상태", "1", "2"], t.Header);
        Assert.Equal(["0107", "01008", "0109"], t.Rows.Select(r => r[0]));
        Assert.Equal(["제출", "제출", "미제출"], t.Rows.Select(r => r[3]));
        Assert.Equal("산소\n수소", t.Rows[0][4]);
        Assert.Equal("0012", t.Rows[0][5]);
        Assert.Equal("네온(교사 수정)", t.Rows[1][4]);
    }

    [Fact]
    public void Questions_the_teacher_did_not_choose_stay_out_of_review_and_export()
    {
        var a = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "산소", "0012"));
        var only = a with { Settings = new AssignmentSettings(1, null, [], [new QuestionSpec("1", null, "탐구 태도")]) };
        var page = _assignments.Pages(a.Id)[0];
        _reviews.Save(page.Id, "2", "정하지 않은 문항을 고친 값");

        var info = _overview.Load(only).Single();
        Assert.Equal(["1"], info.Results[page.Id].Result.Items.Select(i => i.Label));
        Assert.Equal(["1"], info.FinalAnswers().Keys);
        Assert.Empty(info.Edits);
        var t = ResultExport.AssignmentTable(only, _roster.Load(T), _overview.Load(only));
        Assert.Equal(["학번", "이름", "학급", "제출 상태", "1"], t.Header);
        Assert.All(t.Rows, r => Assert.Equal(t.Header.Count, r.Count));
        var section = ResultExport.AssignmentSections(only, _roster.Load(T), _overview.Load(only))[0];
        Assert.Equal(["1"], section.TableRows.Select(r => r[0]));
        Assert.Single(section.Paragraphs);   // 과제·날짜·제출 상태만, 전문은 넣지 않는다

        // 원래 OCR 결과와 수정은 지우지 않으므로, 문항을 다시 정하면 돌아온다.
        Assert.Equal("정하지 않은 문항을 고친 값", _overview.Load(a).Single().FinalAnswers()["2"]);

        // 문항을 하나도 정하지 않은 과제는 읽은 문항을 모두 쓴다.
        var automatic = a with { Settings = new AssignmentSettings(1, null, [], []) };
        Assert.Equal(["1", "2"], _overview.Load(automatic).Single().FinalAnswers().Keys.Order(StringComparer.Ordinal));
        var all = ResultExport.AssignmentTable(automatic, _roster.Load(T), _overview.Load(automatic));
        Assert.Equal("전문", all.Header[^1]);
        Assert.Equal("전문 0\n둘째 줄", all.Rows[0][^1]);
        Assert.Equal(2, ResultExport.AssignmentSections(automatic, _roster.Load(T), _overview.Load(automatic))[0].Paragraphs.Count);
    }

    [Fact]
    public void Chosen_question_that_ocr_did_not_find_is_reported_until_filled_in()
    {
        var a = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "산소", "0012"));
        var renamed = a with { Settings = new AssignmentSettings(1, null, [], [new QuestionSpec("1", null), new QuestionSpec("느낀 점", null)]) };
        var page = _assignments.Pages(a.Id)[0];

        Assert.Equal(["느낀 점"], _overview.Load(renamed).Single().MissingLabels(page.Id));
        _reviews.Save(page.Id, "느낀 점", "직접 적음");
        var info = _overview.Load(renamed).Single();
        Assert.Empty(info.MissingLabels(page.Id));
        Assert.Equal("직접 적음", info.FinalAnswers()["느낀 점"]);
    }

    [Fact]
    public void Answer_split_by_ocr_joins_its_own_question_when_chosen_later()
    {
        var a = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "산소", "0012"));
        var page = _assignments.Pages(a.Id)[0];
        var run = _ocr.CreateRun(a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), [page.Id]);
        _ocr.MarkSending(run.Id, page.Id);
        _ocr.SaveSuccess(run.Id, page.Id, OcrSchema.TryParse("""{"full_text":"","items":[{"label":"Q","text":"하나","illegible":false},{"label":"Q","text":"둘","illegible":false}]}""")!, new OcrUsage(null, null, null));
        _reviews.Save(page.Id, "Q (2)", "고친 둘");

        SubmissionInfo With(string label) => _overview.Load(a with { Settings = new AssignmentSettings(1, null, [], [new QuestionSpec(label, null)]) }).Single();
        Assert.Equal("하나\n고친 둘", With("Q").FinalAnswers()["Q"]);
        Assert.Empty(With("Q (2)").FinalAnswers());
        Assert.Equal(["Q (2)"], With("Q (2)").MissingLabels(page.Id));
    }

    [Fact]
    public void Two_page_answers_join_in_page_order_and_missing_unplaced_question_shows_on_the_last_page()
    {
        var one = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "첫째 쪽", "x"), ("0107", "둘째 쪽", "y"));
        var pages = _assignments.Pages(one.Id);
        var info = _overview.Load(one)[0];
        // 같은 문항을 둘째 쪽에는 교사가 직접 적었다.
        var empty = info.Results[pages[0].Id] with { Result = new OcrPageResult("", []) };
        var two = info with
        {
            Group = info.Group with { Pages = [pages[0], pages[1]] },
            Results = new Dictionary<Guid, PageOcrResult> { [pages[0].Id] = info.Results[pages[0].Id], [pages[1].Id] = empty },
            Edits = [new AnswerEdit(pages[1].Id, "1", "직접 적음", DateTime.UtcNow)],
            Questions = [new QuestionSpec("1", null), new QuestionSpec("느낀 점", null)],
        };
        Assert.Equal("첫째 쪽\n직접 적음", two.FinalAnswers()["1"]);
        Assert.Empty(two.UnreadLabels(pages[0].Id));
        Assert.Equal(["1", "느낀 점"], two.UnreadLabels(pages[1].Id));   // 적은 값은 계속 고칠 수 있다
        Assert.Equal(["느낀 점"], two.MissingLabels(pages[1].Id));
    }

    [Fact]
    public void Xlsx_keeps_leading_zeros_and_newlines_as_text()
    {
        var a = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "산소\n수소", "0012"));
        var path = Path.Combine(_dir, "out", "과제.xlsx");
        TableXlsxWriter.Write(path, [ResultExport.AssignmentTable(a, _roster.Load(T), _overview.Load(a)), ResultExport.UnsortedTable(_overview.Load(a))]);

        using var doc = SpreadsheetDocument.Open(path, false);
        var sheets = doc.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value).ToList();
        Assert.Equal(["IV-1", "분류안됨"], sheets);
        var ws = ((WorksheetPart)doc.WorkbookPart.GetPartById(doc.WorkbookPart.Workbook!.Sheets!.Elements<Sheet>().First().Id!)).Worksheet!;
        var cells = ws.Descendants<Cell>().ToDictionary(c => c.CellReference!.Value!, c => c);
        Assert.Equal("0107", cells["A2"].InlineString!.InnerText);
        Assert.Equal(DocumentFormat.OpenXml.Spreadsheet.CellValues.InlineString, cells["A2"].DataType!.Value);
        Assert.Equal("산소\n수소", cells["E2"].InlineString!.InnerText);
        Assert.Equal("0012", cells["F2"].InlineString!.InnerText);
    }

    [Fact]
    public void Cumulative_collects_mapped_questions_by_date()
    {
        var later = Make("IV-2", new DateOnly(2026, 6, 1), ("0107", "꼼꼼함", "x"));
        var earlier = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "적극적", "y"), ("01008", "성실", "z"));
        var entries = ResultExport.Cumulative([(later, _overview.Load(later)), (earlier, _overview.Load(earlier))]);

        Assert.Equal(3, entries.Count);
        Assert.All(entries, e => Assert.Equal("탐구 태도", e.Common));
        var t = ResultExport.CumulativeTable(entries, _roster.Load(T));
        Assert.Equal(["학번", "이름", "학급", "날짜", "과제", "탐구 태도"], t.Header);
        Assert.Equal([["0107", "IV-1", "적극적"], ["0107", "IV-2", "꼼꼼함"], ["01008", "IV-1", "성실"]],
            t.Rows.Select(r => new[] { r[0], r[4], r[5] }));
        var sections = ResultExport.CumulativeSections(entries, _roster.Load(T));
        Assert.Equal(2, sections.Count);
        Assert.Equal(2, sections[0].TableRows.Count);
    }

    [Fact]
    public void Column_names_go_past_z() => Assert.Equal(["A", "Z", "AA", "AZ", "BA"], new[] { 0, 25, 26, 51, 52 }.Select(TableXlsxWriter.Column));

    private static string? RepoRhwp()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "tools", "rhwp", "rhwp.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    [Fact]
    public async Task Hwpx_one_document_and_per_student_files()
    {
        var rhwp = RepoRhwp();
        Assert.NotNull(rhwp); // scripts/fetch-rhwp.ps1로 받는다
        var a = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "산소\n수소", "0012"), ("01008", "헬륨", ""));
        var sections = ResultExport.AssignmentSections(a, _roster.Load(T), _overview.Load(a));
        var exporter = new HwpxExporter(new ProcessRunner(), rhwp);

        var one = Path.Combine(_dir, "out", "IV-1.hwpx");
        Assert.Null(await exporter.WriteOneAsync(one, "IV-1", sections, CancellationToken.None));
        Assert.True(new FileInfo(one).Length > 1000);
        var text = await ExportText(rhwp!, one);
        Assert.Contains("0107 가상가", text);
        Assert.Contains("0012", text);
        Assert.Contains("01008 가상나", text);

        var folder = Path.Combine(_dir, "out", "per");
        Assert.Empty(await exporter.WritePerStudentAsync(folder, "IV-1", sections, CancellationToken.None));
        Assert.Equal(3, Directory.GetFiles(folder, "*.hwpx").Length);
        Assert.True(File.Exists(Path.Combine(folder, "01008_가상나_IV-1.hwpx")));
    }

    /// <summary>제출 현황표는 학생당 한 행으로 내보내고, 맨 아래에 과제별 제출 수(○/대상)를 붙인다. HWPX는 A4 가로에 범례를 먼저 적는다.</summary>
    [Fact]
    public async Task Status_table_exports_one_row_per_student_with_totals()
    {
        var students = Songeul.Infrastructure.Export.ResultExport.Ordered(_roster.Load(T)).ToList();
        var first = new Assignment(Guid.NewGuid(), T, "IV-1", new DateOnly(2026, 5, 1), ["1-1"], new AssignmentSettings(1, null, []));
        var hidden = new Assignment(Guid.NewGuid(), T, "IV-2", new DateOnly(2026, 5, 2), ["1-1"], new AssignmentSettings(1, null, []));
        var grid = new[]
        {
            new Songeul.Infrastructure.Lookup.StatusGridRow(first, true, ["○", "✕", "…"]),
            new Songeul.Infrastructure.Lookup.StatusGridRow(hidden, false, ["○", "", "○"]),
        };

        var all = Songeul.Infrastructure.Lookup.StudentLookupService.StatusExportTable("제출 현황", students, grid, withClass: true);
        Assert.Equal(["학급", "번호", "학번", "이름", "IV-1", "IV-2 (숨김)"], all.Header);
        Assert.Equal(["1-1", "7", "0107", "가상가", "○", "○"], all.Rows[0]);
        Assert.Equal(["1-1", "8", "01008", "가상나", "✕", ""], all.Rows[1]);
        Assert.Equal(["", "", "", "제출 수", "1/3", "2/2"], all.Rows[^1]);   // 빈칸(대상 아님)은 대상 수에 넣지 않는다
        var one = Songeul.Infrastructure.Lookup.StudentLookupService.StatusExportTable("제출 현황", students, grid, withClass: false);
        Assert.Equal("번호", one.Header[0]);

        var spec = HwpxExporter.TableSpec("2026학년도 1학기 제출 현황", all, [Songeul.Infrastructure.Lookup.StudentLookupService.StatusLegend], landscape: true);
        Assert.Equal(297, spec["page_size"]!["width_mm"]!.GetValue<int>());
        var blocks = spec["blocks"]!.AsArray();
        Assert.Equal("paragraph", blocks[0]!["type"]!.GetValue<string>());
        Assert.Equal(students.Count + 2, blocks[1]!["rows"]!.AsArray().Count);   // 머리줄 + 학생 + 합계
        Assert.Null(HwpxExporter.TableSpec("t", all, [], landscape: false)["page_size"]);

        var rhwp = RepoRhwp();
        Assert.NotNull(rhwp); // scripts/fetch-rhwp.ps1로 받는다
        var path = Path.Combine(_dir, "out", "현황.hwpx");
        Assert.Null(await new HwpxExporter(new ProcessRunner(), rhwp).WriteTableAsync(path, "제출 현황", all, [Songeul.Infrastructure.Lookup.StudentLookupService.StatusLegend], true, CancellationToken.None));
        var text = await ExportText(rhwp!, path);
        Assert.Contains("제출 수", text);
        Assert.Contains("01008", text);
        Assert.Contains("미제출", text);
    }

    private static async Task<string> ExportText(string rhwp, string hwpx)
    {
        var outDir = Path.Combine(Path.GetDirectoryName(hwpx)!, "txt-" + Guid.NewGuid().ToString("N"));
        var r = await new ProcessRunner().RunAsync(rhwp, ["export-text", hwpx, "-o", outDir], null, Path.GetDirectoryName(hwpx)!, TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.Equal(0, r.ExitCode);
        return string.Concat(Directory.GetFiles(outDir, "*.txt").Select(File.ReadAllText));
    }

    [Theory]
    [InlineData("History", "History_")]
    [InlineData("'Quiz'", "Quiz")]
    [InlineData("a/b:c", "a_b_c")]
    public void Sheet_names_are_valid(string name, string expected) => Assert.Equal(expected, ResultExport.Sheet(name));

    /// <summary>31자에서 자를 때 이모지(두 칸 글자)를 가르지 않고, XML에 못 쓰는 글자는 뺀다.</summary>
    [Fact]
    public void Sheet_names_never_split_or_keep_invalid_characters()
    {
        Assert.Equal(new string('a', 30), ResultExport.Sheet(new string('a', 30) + "😀끝"));
        Assert.Equal(new string('b', 29) + "😀", ResultExport.Sheet(new string('b', 29) + "😀끝"));
        Assert.Equal("가나", ResultExport.Sheet("가\uD800나\uFFFE"));
    }

    [Fact]
    public void Incomplete_two_page_submission_is_not_submitted()
    {
        var a = new Assignment(Guid.NewGuid(), T, "두 쪽", new DateOnly(2026, 5, 1), ["1-1"], new AssignmentSettings(2, null, [], [new QuestionSpec("1", null, "탐구 태도")]));
        _assignments.Create(a, _roster.Load(T).Select(s => s.StudentId).ToList());
        var src = Path.Combine(_dir, "src", "two", "0.jpg");
        TestFiles.Jpg(src);
        new ScanImporter(_assignments).Import(a, AssignmentFolders.For(Path.Combine(_dir, "work"), a), [src]);
        var page = _assignments.Pages(a.Id)[0];
        _links.Confirm(a.Id, page.Id, S("0107").StudentId);
        var run = _ocr.CreateRun(a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), [page.Id]);
        _ocr.MarkSending(run.Id, page.Id);
        _ocr.SaveSuccess(run.Id, page.Id, new OcrPageResult("x", [new OcrItem("1", "답", false)]), new OcrUsage(null, null, null));
        var infos = _overview.Load(a);
        Assert.Equal(ResultExport.WaitingOcr, ResultExport.AssignmentTable(a, _roster.Load(T), infos).Rows[0][3]);
        Assert.Empty(ResultExport.Cumulative([(a, infos)]));
    }

    [Fact]
    public async Task Per_student_hwpx_never_overwrites()
    {
        var rhwp = RepoRhwp();
        Assert.NotNull(rhwp);
        var a = Make("IV-1", new DateOnly(2026, 5, 1), ("0107", "산소", "1"));
        var sections = ResultExport.AssignmentSections(a, _roster.Load(T), _overview.Load(a)).Take(1).ToList();
        var exporter = new HwpxExporter(new ProcessRunner(), rhwp);
        var folder = Path.Combine(_dir, "per2");
        await exporter.WritePerStudentAsync(folder, "IV-1", sections, CancellationToken.None);
        await exporter.WritePerStudentAsync(folder, "IV-1", sections, CancellationToken.None);
        Assert.Equal(2, Directory.GetFiles(folder, "*.hwpx").Length);
    }
}
