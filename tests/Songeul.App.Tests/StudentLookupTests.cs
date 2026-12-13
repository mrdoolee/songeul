using System.Text.Json.Nodes;
using System.Windows.Documents;
using Songeul.App.Services;
using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Ocr;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Lookup;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Scans;

namespace Songeul.App.Tests;

/// <summary>Apps Script 대신 받은 요청을 기록하고 Logic.js와 같은 규칙으로 답한다.</summary>
internal sealed class FakeGas : IGasClient
{
    public List<JsonObject> Requests { get; } = [];
    public string Token { get; set; } = "tok";
    public bool Down { get; set; }

    /// <summary>이 요청만 실패시킨다(예: 링크 등록 응답이 사라진 경우). 버전 확인 등 다른 요청은 그대로 받는다.</summary>
    public string? DownOn { get; set; }
    public int Version { get; set; } = GasScript.Version;

    /// <summary>요청을 받을 때마다(응답 전에) 할 일.</summary>
    public Action<JsonObject>? OnPost { get; set; }

    public Task<GasResult> PostAsync(string url, JsonObject payload, CancellationToken cancellation)
    {
        Requests.Add(JsonNode.Parse(payload.ToJsonString())!.AsObject());
        OnPost?.Invoke(payload);
        if (Down || (DownOn is not null && payload["action"]?.GetValue<string>() == DownOn)) return Task.FromResult(new GasResult(false, "웹 앱에 연결하지 못했습니다", null));
        if (payload["action"]?.GetValue<string>() == "hello")
            return Task.FromResult(new GasResult(true, null, new JsonObject
            {
                ["ok"] = true, ["version"] = Version, ["proof"] = StudentLookupService.Proof(Token, payload["nonce"]!.GetValue<string>()),
            }));
        return Task.FromResult(payload["token"]?.GetValue<string>() == Token
            ? new GasResult(true, null, new JsonObject { ["ok"] = true, ["version"] = Version })
            : new GasResult(false, "웹 앱의 코드가 이 PC에서 복사한 코드와 다릅니다. [코드 복사]로 다시 붙여 넣으세요.", null));
    }
}

internal sealed class FakePrint : IPrintPreview
{
    public FixedDocument? Document { get; private set; }
    public void Show(FixedDocument document, string title) => Document = document;
}

[Collection("Wpf")]
public sealed class StudentLookupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"songeul-look-{Guid.NewGuid():N}");
    private readonly Database _db;
    private readonly RosterRepository _roster;
    private readonly FakeGas _gas = new();
    private readonly FakePrint _print = new();
    private readonly FakeDialogs _dialogs = new();
    private static readonly Term T = new(2026, 1);
    private const string Url = "https://script.google.com/macros/s/AKfycbTESTDEPLOYMENT0123456789/exec";

    public StudentLookupTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new Database(Path.Combine(_dir, "app.db"));
        _db.Migrate();
        _roster = new RosterRepository(_db);
        _roster.AddTerm(T);
        var rows = Enumerable.Range(1, 11).Select(n => new IncomingRosterRow(new ValidRosterRow(n + 1, $"01{n:00}", $"가상{n}", 1, 1, n, "1-1", false), "1-1")).ToList();
        _roster.Apply(T, RosterDiff.Compute([], rows), RosterApplyOptions.None);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private StudentLookupViewModel Vm(out SecretStore secrets)
    {
        var assignments = new AssignmentRepository(_db);
        var overview = new SubmissionOverview(assignments, new LinkRepository(_db), new OcrRepository(_db), _roster, new ReviewRepository(_db));
        var repo = new LookupRepository(_db);
        secrets = new SecretStore(Path.Combine(_dir, "secrets"));
        secrets.Set(StudentLookupViewModel.UrlKey, Url);
        secrets.Set(StudentLookupViewModel.TokenKey, "tok");
        return new StudentLookupViewModel(_roster, repo, new StudentLookupService(repo, _gas, overview, assignments, _roster), secrets, _dialogs, _print) { Term = T };
    }

    [Fact]
    public async Task Issue_registers_hash_only_and_links_use_random_ids()
    {
        var vm = Vm(out _);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        Assert.Equal(11, vm.Students.Count(s => s.State == "링크 있음"));
        var req = _gas.Requests.First(r => r["action"]!.GetValue<string>() == "setCode");
        Assert.Equal(64, req["codeHash"]!.GetValue<string>().Length);
        Assert.DoesNotContain("가상", req.ToJsonString());
        Assert.DoesNotContain("0101", req.ToJsonString());

        vm.CopyLinkCommand.Execute(vm.Students[0]);
        var link = Assert.Single(_dialogs.CopiedSecrets);
        Assert.Empty(_dialogs.Copied);   // 학생 링크는 클립보드 기록에 남기지 않는 복사로만
        Assert.StartsWith(Url + "?k=", link);
        var code = link[(Url.Length + 3)..];
        // 시트에는 조회코드와 학번을 함께 해시한 값만 간다(학번 0101 → 101).
        Assert.Equal(LookupRepository.Hash(code + "\n101"), req["codeHash"]!.GetValue<string>());
        Assert.Equal(LookupRepository.LinkHash(code, " 01-01"), req["codeHash"]!.GetValue<string>());
    }

    [Fact]
    public async Task Links_from_before_the_number_check_need_reissue()
    {
        var vm = Vm(out _);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        using (var c = _db.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "UPDATE lookup_codes SET link_version = 1";
            cmd.ExecuteNonQuery();
        }
        vm.Refresh();
        Assert.All(vm.Students, s => Assert.False(s.Active));
        Assert.Equal("다시 발급 필요(학번 확인 방식)", vm.Students[0].State);
        _gas.Requests.Clear();
        await vm.IssueMissingCommand.ExecuteAsync(null);
        Assert.Equal(11, _gas.Requests.Count(r => r["action"]!.GetValue<string>() == "setCode"));
        Assert.All(vm.Students, s => Assert.True(s.Active));
    }

    [Fact]
    public async Task Regenerate_needs_confirmation_and_replaces_code()
    {
        var vm = Vm(out _);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        vm.CopyLinkCommand.Execute(vm.Students[0]);
        vm.Students[0].IsChecked = true;
        await vm.RegenerateCommand.ExecuteAsync(null);
        Assert.Contains("무효", vm.Problem);
        vm.Students[0].IsChecked = true;
        vm.ConfirmRegenerate = true;
        await vm.RegenerateCommand.ExecuteAsync(null);
        vm.CopyLinkCommand.Execute(vm.Students[0]);
        Assert.NotEqual(_dialogs.CopiedSecrets[0], _dialogs.CopiedSecrets[1]);
    }

    [Fact]
    public async Task Failed_registration_then_retry_activates_new_code()
    {
        var vm = Vm(out _);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        vm.CopyLinkCommand.Execute(vm.Students[0]);
        _gas.DownOn = "setCode";
        vm.Students[0].IsChecked = true;
        vm.ConfirmRegenerate = true;
        await vm.RegenerateCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Problem);
        _gas.DownOn = null;
        vm.Students[0].IsChecked = true;
        await vm.IssueMissingCommand.ExecuteAsync(null);
        vm.CopyLinkCommand.Execute(vm.Students[0]);
        Assert.NotEqual(_dialogs.CopiedSecrets[0], _dialogs.CopiedSecrets[1]);
        Assert.Equal("링크 있음", vm.Students[0].State);
    }

    [Fact]
    public async Task Revoke_removes_link()
    {
        var vm = Vm(out _);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        vm.Students[2].IsChecked = true;
        await vm.RevokeCommand.ExecuteAsync(null);
        Assert.Equal("폐기됨", vm.Students[2].State);
        Assert.Equal("revoke", _gas.Requests[^1]["action"]!.GetValue<string>());
    }

    [Fact]
    public async Task Eleven_cards_make_two_a4_pages_in_number_order()
    {
        var vm = Vm(out _);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                vm.PrintCardsCommand.Execute(null);
                // 눈으로 확인할 수 있게 첫 장을 그림으로 남긴다: %TEMP%\songeul-render\cards.png
                var page = _print.Document!.Pages[0].Child;
                page.Measure(new System.Windows.Size(page.Width, page.Height));
                page.Arrange(new System.Windows.Rect(0, 0, page.Width, page.Height));
                page.UpdateLayout();
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)page.Width, (int)page.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                bmp.Render(page);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                var dir = Path.Combine(Path.GetTempPath(), "songeul-render");
                Directory.CreateDirectory(dir);
                using var f = File.Create(Path.Combine(dir, "cards.png"));
                enc.Save(f);
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
        Assert.Equal(2, _print.Document!.Pages.Count);
        Assert.Equal(["1학년 1반 1번", "1학년 1반 2번"], vm.Students.Take(2).Select(s => s.Caption));
    }

    [Fact]
    public async Task Status_push_sends_random_ids_and_tracks_unsent_changes()
    {
        var assignments = new AssignmentRepository(_db);
        var a = new Assignment(Guid.NewGuid(), T, "IV-1", new DateOnly(2026, 5, 1), ["1-1"], new AssignmentSettings(1, null, []));
        assignments.Create(a, _roster.Load(T).Select(s => s.StudentId).ToList());
        var vm = Vm(out _);
        vm.Assignment = a;
        Assert.Contains("보내지 않은 변경", vm.PushState);
        await vm.PushStatusCommand.ExecuteAsync(null);
        Assert.Contains("최신", vm.PushState);
        var push = _gas.Requests.Single(r => r["action"]!.GetValue<string>() == "pushStatus");
        Assert.Equal(11, push["rows"]!.AsArray().Count);
        Assert.All(push["rows"]!.AsArray(), r => Assert.Equal("미제출", r!["status"]!.GetValue<string>()));
        Assert.DoesNotContain("가상", push.ToJsonString());

        // 제출이 생기면 다시 보낼 변경이 있다.
        var src = Path.Combine(_dir, "src", "a.jpg");
        TestFiles.Jpg(src);
        new ScanImporter(assignments).Import(a, AssignmentFolders.For(Path.Combine(_dir, "work"), a), [src]);
        var page = assignments.Pages(a.Id)[0];
        new LinkRepository(_db).Confirm(a.Id, page.Id, _roster.Load(T)[0].StudentId);
        var ocr = new OcrRepository(_db);
        var run = ocr.CreateRun(a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), [page.Id]);
        ocr.MarkSending(run.Id, page.Id);
        ocr.SaveSuccess(run.Id, page.Id, new OcrPageResult("x", []), new OcrUsage(null, null, null));
        vm.Assignment = null;
        vm.Assignment = a;
        Assert.Contains("보내지 않은 변경", vm.PushState);
    }

    /// <summary>문항을 정한 과제에 첫 학생의 처리된 제출본(답 "산소")을 만든다.</summary>
    private Assignment SubmittedWithQuestions(string name, DateOnly on)
    {
        var assignments = new AssignmentRepository(_db);
        var a = new Assignment(Guid.NewGuid(), T, name, on, ["1-1"], new AssignmentSettings(1, null, [], [new QuestionSpec("결론", null), new QuestionSpec("근거", null)]));
        assignments.Create(a, _roster.Load(T).Select(s => s.StudentId).ToList());
        var src = Path.Combine(_dir, "src", name + ".jpg");
        TestFiles.Jpg(src);
        new ScanImporter(assignments).Import(a, AssignmentFolders.For(Path.Combine(_dir, "work"), a), [src]);
        var page = assignments.Pages(a.Id)[0];
        new LinkRepository(_db).Confirm(a.Id, page.Id, _roster.Load(T)[0].StudentId);
        var ocr = new OcrRepository(_db);
        var run = ocr.CreateRun(a.Id, new OcrRunSettings(EngineKind.Claude, "sonnet", null), [page.Id]);
        ocr.MarkSending(run.Id, page.Id);
        ocr.SaveSuccess(run.Id, page.Id, new OcrPageResult("전문 결론 산소 그리고 이름", [new OcrItem("결론", "산소", false)]), new OcrUsage(null, null, null));
        return a;
    }

    [Fact]
    public async Task Status_push_carries_answers_of_chosen_questions_only()
    {
        var a = SubmittedWithQuestions("IV-2", new DateOnly(2026, 5, 2));
        var vm = Vm(out _);
        vm.Assignment = a;
        await vm.PushStatusCommand.ExecuteAsync(null);
        var rows = _gas.Requests.Single(r => r["action"]!.GetValue<string>() == "pushStatus")["rows"]!.AsArray();
        var first = rows[0]!;
        Assert.Equal("제출", first["status"]!.GetValue<string>());
        var answers = first["answers"]!.AsArray();
        Assert.Equal(["결론", "근거"], answers.Select(x => x!["q"]!.GetValue<string>()));
        Assert.Equal(["산소", ""], answers.Select(x => x!["a"]!.GetValue<string>()));
        Assert.DoesNotContain("전문", rows.ToJsonString());   // 전문은 올리지 않는다
        Assert.All(rows.Skip(1), r => Assert.Empty(r!["answers"]!.AsArray()));   // 미제출 학생은 답 없음
    }

    [Fact]
    public async Task Layout_order_and_hiding_are_saved_and_sent()
    {
        var first = SubmittedWithQuestions("첫째", new DateOnly(2026, 3, 1));
        var second = SubmittedWithQuestions("둘째", new DateOnly(2026, 4, 1));
        var vm = Vm(out _);
        vm.RefreshLayout();
        Assert.Equal(["첫째", "둘째"], vm.LayoutRows.Select(r => r.Assignment.Name));   // 기본: 배정일순
        vm.MoveDownCommand.Execute(vm.LayoutRows[0]);
        vm.LayoutRows[0].IsVisible = false;   // 둘째 숨김
        var again = Vm(out _);
        again.RefreshLayout();
        Assert.Equal(["둘째", "첫째"], again.LayoutRows.Select(r => r.Assignment.Name));
        Assert.False(again.LayoutRows[0].IsVisible);
        await again.PushLayoutCommand.ExecuteAsync(null);
        var items = _gas.Requests.Single(r => r["action"]!.GetValue<string>() == "setLayout")["items"]!.AsArray();
        Assert.Equal([StudentLookupService.SheetId(second), StudentLookupService.SheetId(first)], items.Select(i => i!["assignmentId"]!.GetValue<string>()));
        Assert.Equal([false, true], items.Select(i => i!["visible"]!.GetValue<bool>()));
        Assert.Equal([0, 1], items.Select(i => i!["position"]!.GetValue<int>()));

        // 지운 과제의 설정은 빠지고, 새 과제는 끝에 붙는다.
        new AssignmentRepository(_db).Delete(first.Id);
        var third = SubmittedWithQuestions("셋째", new DateOnly(2026, 2, 1));
        again.RefreshLayout();
        Assert.Equal(["둘째", "셋째"], again.LayoutRows.Select(r => r.Assignment.Name));
    }

    [Fact]
    public void Status_table_marks_each_student_per_assignment()
    {
        var a = SubmittedWithQuestions("IV-3", new DateOnly(2026, 5, 3));
        var assignments = new AssignmentRepository(_db);
        var partial = new Assignment(Guid.NewGuid(), T, "일부 대상", new DateOnly(2026, 5, 4), ["1-1"], new AssignmentSettings(1, null, []));
        assignments.Create(partial, [_roster.Load(T)[1].StudentId]);
        var vm = Vm(out _);
        vm.RefreshLayout();
        vm.Refresh();
        var table = vm.StatusTable!.Table!;
        Assert.Equal("과제", table.Columns[0].Caption);
        Assert.Equal(12, table.Columns.Count);   // 과제 + 학생 11명
        Assert.Equal("1-1 1 가상1", table.Columns[1].Caption);
        Assert.Equal("IV-3", table.Rows[0][0]);
        Assert.Equal("○", table.Rows[0][1]);
        Assert.Equal("✕", table.Rows[0][2]);
        Assert.Equal("일부 대상", table.Rows[1][0]);
        Assert.Equal("", table.Rows[1][1]);   // 대상 아님
        Assert.Equal("✕", table.Rows[1][2]);
        vm.LayoutRows[1].IsVisible = false;
        Assert.Equal("일부 대상 (숨김)", vm.StatusTable!.Table!.Rows[1][0]);
    }

    /// <summary>학급 고르기는 ‘전체’로 시작하고, 한 학급을 골랐다가 다시 ‘전체’로 돌아갈 수 있다.</summary>
    [Fact]
    public void Class_picker_starts_with_all_and_can_go_back_to_it()
    {
        var vm = Vm(out _);
        Assert.Equal([StudentLookupViewModel.AllClasses, "1-1"], vm.Classes);
        Assert.Equal(StudentLookupViewModel.AllClasses, vm.SelectedClass);
        Assert.Equal("1-1 1 가상1", vm.StatusTable!.Table!.Columns[1].Caption);   // 전체: 학급 이름을 붙인다
        vm.SelectedClass = "1-1";
        Assert.Equal("1 가상1", vm.StatusTable!.Table!.Columns[1].Caption);
        vm.SelectedClass = StudentLookupViewModel.AllClasses;
        Assert.Equal("1-1 1 가상1", vm.StatusTable!.Table!.Columns[1].Caption);
        Assert.Equal(11, vm.Students.Count);
        vm.Refresh();   // 목록을 다시 읽어도 고른 값은 그대로
        Assert.Equal(StudentLookupViewModel.AllClasses, vm.SelectedClass);
    }

    /// <summary>제출 현황표를 XLSX로 저장하면 학생당 한 행, 맨 아래 과제별 제출 수가 붙는다. rhwp가 없으면 HWPX는 이유를 알린다.</summary>
    [Fact]
    public async Task Status_table_saves_to_xlsx_one_row_per_student()
    {
        SubmittedWithQuestions("IV-3", new DateOnly(2026, 5, 3));
        var vm = Vm(out _);
        vm.RefreshLayout();
        vm.Refresh();
        var path = Path.Combine(_dir, "out", "현황.xlsx");
        _dialogs.SavePath = path;
        vm.ExportStatusXlsxCommand.Execute(null);
        Assert.Null(vm.Problem);

        using (var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(path, false))
        {
            var book = doc.WorkbookPart!;
            var first = book.Workbook!.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().First();
            var ws = ((DocumentFormat.OpenXml.Packaging.WorksheetPart)book.GetPartById(first.Id!)).Worksheet!;
            var cells = ws.Descendants<DocumentFormat.OpenXml.Spreadsheet.Cell>().ToDictionary(c => c.CellReference!.Value!, c => c.InnerText);
            Assert.Equal("학급", cells["A1"]);
            Assert.Equal("IV-3", cells["E1"]);
            Assert.Equal("가상1", cells["D2"]);
            Assert.Equal("○", cells["E2"]);
            Assert.Equal("✕", cells["E3"]);
            Assert.Equal("제출 수", cells["D13"]);
            Assert.Equal("1/11", cells["E13"]);
        }

        _dialogs.SavePath = Path.Combine(_dir, "out", "현황.hwpx");
        await vm.ExportStatusHwpxCommand.ExecuteAsync(null);
        Assert.Contains("rhwp", vm.Problem);
    }

    private void Sql(string sql)
    {
        using var c = _db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public async Task Old_script_blocks_issuing_and_pushing()
    {
        var a = SubmittedWithQuestions("IV-4", new DateOnly(2026, 5, 5));
        var vm = Vm(out _);
        vm.Assignment = a;
        _gas.Version = 2;
        await vm.IssueMissingCommand.ExecuteAsync(null);
        Assert.Contains("예전 버전", vm.Problem);
        await vm.PushStatusCommand.ExecuteAsync(null);
        Assert.Contains("예전 버전", vm.Problem);
        await vm.PushLayoutCommand.ExecuteAsync(null);
        Assert.Contains("예전 버전", vm.Problem);
        Assert.All(_gas.Requests, r => Assert.Equal("ping", r["action"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Status_push_also_sends_the_layout()
    {
        var a = SubmittedWithQuestions("IV-5", new DateOnly(2026, 5, 6));
        var vm = Vm(out _);
        vm.Assignment = a;
        await vm.PushStatusCommand.ExecuteAsync(null);
        Assert.Equal(["ping", "setLayout", "pushStatus"], _gas.Requests.Select(r => r["action"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Changed_student_number_needs_a_new_link()
    {
        var vm = Vm(out _);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        Assert.True(vm.Students[0].Active);
        Sql("UPDATE roster_entries SET student_number = '0199' WHERE student_number = '0101'");
        vm.Refresh();
        Assert.False(vm.Students[0].Active);
        Assert.Equal("다시 발급 필요(학번 바뀜)", vm.Students[0].State);
        _gas.Requests.Clear();
        await vm.IssueMissingCommand.ExecuteAsync(null);
        var sent = _gas.Requests.Single(r => r["action"]!.GetValue<string>() == "setCode");
        Assert.True(vm.Students[0].Active);
        vm.CopyLinkCommand.Execute(vm.Students[0]);
        var code = _dialogs.CopiedSecrets.Last()[(Url.Length + 3)..];
        Assert.Equal(LookupRepository.LinkHash(code, "0199"), sent["codeHash"]!.GetValue<string>());
    }

    [Fact]
    public void Own_name_and_number_in_answers_are_masked()
    {
        var s = _roster.Load(T).First(x => x.StudentNumber == "0110");   // 가상10, 학번 0110
        Assert.Equal("저는 가OO0 (****)이고 친구 가상2와 함께 0110호에서", StudentLookupService.Mask("저는 가상10 (0110)이고 친구 가상2와 함께 0110호에서", s)
            .Replace("****호", "0110호"));
        Assert.Equal("가OO0 **** 와 ****", StudentLookupService.Mask("가 상 1 0 01-10 와 0 1 1 0", s));
        Assert.Equal("홍O동", StudentLookupService.MaskName("홍길동"));
        Assert.Equal("남OO수", StudentLookupService.MaskName("남궁민수"));
        Assert.Equal("김O", StudentLookupService.MaskName("김철"));
        Assert.Equal("0", LookupRepository.NormalizeNumber("0000"));
        Assert.Equal("101", LookupRepository.NormalizeNumber(" 01-01 "));
    }

    [Fact]
    public async Task Deleted_assignment_is_removed_from_the_sheet()
    {
        var a = SubmittedWithQuestions("지울 과제", new DateOnly(2026, 5, 7));
        var vm = Vm(out _);
        vm.QueueRemoval(a);
        await vm.RemoveAssignmentAsync(a);
        var req = _gas.Requests.Single();
        Assert.Equal("removeAssignment", req["action"]!.GetValue<string>());
        Assert.Equal(StudentLookupService.SheetId(a), req["assignmentId"]!.GetValue<string>());
        Assert.Contains("지웠습니다", vm.StatusMessage);
        Assert.Empty(new LookupRepository(_db).PendingRemovals(StudentLookupService.RemovalKey(Url)));
    }

    [Fact]
    public void Removal_key_ignores_how_the_same_url_is_written()
        => Assert.Equal(StudentLookupService.RemovalKey(Url), StudentLookupService.RemovalKey(Url.Replace("script.google.com", "SCRIPT.google.com:443")));

    [Fact]
    public async Task Removal_waits_for_the_deployment_that_had_the_answers()
    {
        var a = SubmittedWithQuestions("지울 과제", new DateOnly(2026, 5, 7));
        var vm = Vm(out var secrets);
        _gas.DownOn = "removeAssignment";
        vm.QueueRemoval(a);
        await vm.RemoveAssignmentAsync(a);
        _gas.DownOn = null;
        const string other = "https://script.google.com/macros/s/AKfycbOTHERDEPLOYMENT0123456789/exec";
        secrets.Set(StudentLookupViewModel.UrlKey, other);
        _gas.Requests.Clear();
        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.DoesNotContain(_gas.Requests, r => r["action"]!.GetValue<string>() == "removeAssignment");
        Assert.Single(new LookupRepository(_db).PendingRemovals(StudentLookupService.RemovalKey(Url)));
        secrets.Set(StudentLookupViewModel.UrlKey, Url);
        await vm.TestConnectionCommand.ExecuteAsync(null);   // [연결 확인]도 남은 것을 지운다
        Assert.Empty(new LookupRepository(_db).PendingRemovals(StudentLookupService.RemovalKey(Url)));
    }

    [Fact]
    public async Task Failed_removal_is_retried_on_the_next_push()
    {
        var a = SubmittedWithQuestions("지울 과제", new DateOnly(2026, 5, 7));
        var b = SubmittedWithQuestions("남길 과제", new DateOnly(2026, 5, 8));
        var vm = Vm(out _);
        _gas.DownOn = "removeAssignment";
        vm.QueueRemoval(a);
        await vm.RemoveAssignmentAsync(a);
        Assert.Contains("아직 지우지 못했습니다", vm.StatusMessage);
        Assert.Single(new LookupRepository(_db).PendingRemovals(StudentLookupService.RemovalKey(Url)));
        _gas.DownOn = null;
        _gas.Requests.Clear();
        vm.Assignment = b;
        await vm.PushStatusCommand.ExecuteAsync(null);
        Assert.Contains(_gas.Requests, r => r["action"]!.GetValue<string>() == "removeAssignment" && r["assignmentId"]!.GetValue<string>() == StudentLookupService.SheetId(a));
        Assert.Empty(new LookupRepository(_db).PendingRemovals(StudentLookupService.RemovalKey(Url)));
    }

    [Fact]
    public async Task Wrong_token_is_reported()
    {
        var vm = Vm(out var secrets);
        secrets.Set(StudentLookupViewModel.TokenKey, "wrong");
        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.Contains("코드 복사", vm.ConnectionText);
    }

    [Fact]
    public void Copy_code_makes_token_once_and_reuses_it()
    {
        var vm = Vm(out var secrets);
        secrets.Set(StudentLookupViewModel.TokenKey, null);
        vm.CopyCodeCommand.Execute(null);
        var token = secrets.Get(StudentLookupViewModel.TokenKey)!;
        Assert.True(GasScript.IsToken(token));
        Assert.Equal(GasScript.Build(token), _dialogs.CopiedSecrets.Single());
        Assert.Empty(_dialogs.Copied);   // 토큰이 든 코드는 클립보드 기록에 남기지 않는 복사로만
        vm.CopyCodeCommand.Execute(null);
        Assert.Equal(token, secrets.Get(StudentLookupViewModel.TokenKey));
        Assert.Equal(_dialogs.CopiedSecrets[0], _dialogs.CopiedSecrets[1]);
    }

    [Fact]
    public void Check_all_and_uncheck_all_cover_shown_students()
    {
        var vm = Vm(out _);
        vm.CheckAllCommand.Execute(null);
        Assert.Equal(11, vm.Students.Count);
        Assert.All(vm.Students, s => Assert.True(s.IsChecked));
        vm.UncheckAllCommand.Execute(null);
        Assert.All(vm.Students, s => Assert.False(s.IsChecked));
    }

    [Fact]
    public void Open_editor_opens_new_apps_script_project()
    {
        var vm = Vm(out _);
        vm.OpenEditorCommand.Execute(null);
        Assert.Equal(["https://script.new"], _dialogs.OpenedLinks);
    }

    [Fact]
    public async Task Save_before_copying_code_asks_to_copy_first()
    {
        var vm = Vm(out var secrets);
        secrets.Set(StudentLookupViewModel.TokenKey, null);
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        Assert.Contains("코드 복사", vm.ConnectionText);
        Assert.Empty(_gas.Requests);
    }

    [Fact]
    public async Task Copied_code_connects_with_its_token()
    {
        var vm = Vm(out var secrets);
        secrets.Set(StudentLookupViewModel.TokenKey, null);
        secrets.Set(StudentLookupViewModel.UrlKey, null);
        vm.CopyCodeCommand.Execute(null);
        _gas.Token = secrets.Get(StudentLookupViewModel.TokenKey)!;
        vm.WebAppUrl = "  " + Url + "  ";
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        Assert.Equal("연결됨", vm.ConnectionText);
        Assert.Equal(Url, secrets.Get(StudentLookupViewModel.UrlKey));
        Assert.Equal(["hello", "ping"], _gas.Requests.Select(r => r["action"]!.GetValue<string>()));
        Assert.Null(_gas.Requests[0]["token"]);
        Assert.Equal(_gas.Token, _gas.Requests[1]["token"]!.GetValue<string>());
    }

    [Fact]
    public async Task Same_deployment_with_uppercase_host_keeps_links()
    {
        var vm = Vm(out var secrets);
        vm.WebAppUrl = Url.Replace("script.google.com", "SCRIPT.Google.com");
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        Assert.Equal("연결됨", vm.ConnectionText);
        Assert.Equal(Url, secrets.Get(StudentLookupViewModel.UrlKey));
    }

    [Fact]
    public async Task Legacy_uppercase_url_stays_when_same_deployment()
    {
        var vm = Vm(out var secrets);
        var legacy = Url.Replace("script.google.com", "Script.Google.com");
        secrets.Set(StudentLookupViewModel.UrlKey, legacy);
        vm.WebAppUrl = Url;
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        Assert.Equal("연결됨", vm.ConnectionText);
        Assert.Equal(legacy, secrets.Get(StudentLookupViewModel.UrlKey));
    }

    [Fact]
    public async Task Url_of_other_code_gets_no_token()
    {
        var vm = Vm(out var secrets);
        secrets.Set(StudentLookupViewModel.UrlKey, null);
        _gas.Token = "someone-elses-token-abcdefghijklmnopqrstuv";
        vm.WebAppUrl = Url;
        await vm.SaveSettingsCommand.ExecuteAsync(null);
        Assert.Equal(StudentLookupService.NotThisCode, vm.ConnectionText);
        Assert.Null(secrets.Get(StudentLookupViewModel.UrlKey));
        Assert.All(_gas.Requests, r => Assert.Null(r["token"]));
    }

    [Fact]
    public void Rotate_token_needs_confirmation_and_copies_new_code()
    {
        var vm = Vm(out var secrets);
        vm.CopyCodeCommand.Execute(null);
        var before = secrets.Get(StudentLookupViewModel.TokenKey);
        _dialogs.ConfirmAnswer = false;
        vm.RotateTokenCommand.Execute(null);
        Assert.Equal(before, secrets.Get(StudentLookupViewModel.TokenKey));
        _dialogs.ConfirmAnswer = true;
        vm.RotateTokenCommand.Execute(null);
        var after = secrets.Get(StudentLookupViewModel.TokenKey)!;
        Assert.NotEqual(before, after);
        Assert.Equal(GasScript.Build(after), _dialogs.CopiedSecrets.Last());
        Assert.Contains("새 버전", vm.ConnectionText);
    }

    [Fact]
    public async Task Old_script_version_asks_to_update()
    {
        var vm = Vm(out _);
        _gas.Version = 1;
        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.Contains("새 버전", vm.ConnectionText);
        Assert.StartsWith("연결됨", vm.ConnectionText);
    }

    [Theory]
    [InlineData("https://script.google.com/macros/s/AKfycbTESTDEPLOYMENT0123456789/exec", true)]
    [InlineData("https://evilscript.google.com/macros/s/AKfycbTESTDEPLOYMENT0123456789/exec", false)]
    [InlineData("https://script.google.com.evil.io/macros/s/AKfycbTESTDEPLOYMENT0123456789/exec", false)]
    [InlineData("http://script.google.com/macros/s/AKfycbTESTDEPLOYMENT0123456789/exec", false)]
    [InlineData("https://script.google.com/macros/s/AKfycbTESTDEPLOYMENT0123456789/dev", false)]
    public void Only_exact_web_app_urls_receive_the_token(string url, bool ok) => Assert.Equal(ok, GasClient.IsWebAppUrl(url, out _));

    [Fact]
    public async Task Lost_response_retries_same_code()
    {
        var vm = Vm(out _);
        _gas.DownOn = "setCode";
        vm.Students[0].IsChecked = true;
        await vm.IssueMissingCommand.ExecuteAsync(null);
        var first = _gas.Requests[^1]["codeHash"]!.GetValue<string>();
        _gas.DownOn = null;
        vm.Students[0].IsChecked = true;
        await vm.IssueMissingCommand.ExecuteAsync(null);
        Assert.Equal(first, _gas.Requests[^1]["codeHash"]!.GetValue<string>());
        Assert.Equal("링크 있음", vm.Students[0].State);
    }

    [Fact]
    public async Task New_deployment_invalidates_links_until_reissued()
    {
        var vm = Vm(out var secrets);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        secrets.Set(StudentLookupViewModel.UrlKey, "https://script.google.com/macros/s/AKfycbOTHERDEPLOYMENT987654321/exec");
        vm.Refresh();
        Assert.All(vm.Students, s => Assert.Equal("다른 배포의 링크", s.State));
    }

    [Fact]
    public void Url_with_fragment_is_rejected_and_links_have_no_fragment()
    {
        Assert.False(GasClient.IsWebAppUrl(Url + "#x", out _));
        Assert.Equal(Url + "?k=abc", StudentLookupService.Link(Url, "abc"));
    }

    [Fact]
    public async Task Lost_regeneration_reply_marks_link_unconfirmed()
    {
        var vm = Vm(out _);
        await vm.IssueMissingCommand.ExecuteAsync(null);
        _gas.DownOn = "setCode";
        vm.Students[0].IsChecked = true;
        vm.ConfirmRegenerate = true;
        await vm.RegenerateCommand.ExecuteAsync(null);
        Assert.False(vm.Students[0].Active);
        Assert.StartsWith("등록 확인 필요", vm.Students[0].State);
        _dialogs.CopiedSecrets.Clear();
        vm.CopyLinkCommand.Execute(vm.Students[0]);
        Assert.Empty(_dialogs.CopiedSecrets);
    }

    [Fact]
    public async Task Student_deleted_while_issuing_gets_no_code()
    {
        var vm = Vm(out _);
        var gone = vm.Students[^1].Student;
        // 첫 학생의 등록을 기다리는 사이 마지막 학생을 명단에서 지운다
        _gas.OnPost = _ =>
        {
            _gas.OnPost = null;
            _roster.DeleteEntry(gone);
        };

        await vm.IssueMissingCommand.ExecuteAsync(null);

        Assert.Contains("명단에서 지운 학생", vm.Problem);
        Assert.Equal(10, _gas.Requests.Count(r => r["action"]!.GetValue<string>() == "setCode"));
        Assert.Null(new LookupRepository(_db).Get(gone.StudentId, T));
    }
}
