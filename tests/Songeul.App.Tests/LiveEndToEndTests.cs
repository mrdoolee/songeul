using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Songeul.App.ViewModels;
using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Matching;
using Songeul.Core.Ocr;
using Songeul.Core.Roster;
using Songeul.Infrastructure.Lookup;
using Songeul.Infrastructure.Ocr;
using Songeul.Infrastructure.Scans;
using Songeul.Infrastructure.Storage;
using Songeul.Infrastructure.Tests.Recognition;

namespace Songeul.App.Tests;

/// <summary>
/// 가상 학생 4명의 3쪽 학습지로 명단 → 과제(3쪽) → 스캔(빠진 쪽 나중에 붙이기) → PC 안 학생 연결 → 개인정보 제거 →
/// 실제 OCR 엔진 → 문항별 답 → XLSX·HWPX 출력 → 학생 조회 답까지 이어 본다.
/// SONGEUL_E2E_ENGINE(codex|claude|gemini)이 있을 때만 실행한다(외부 OCR 사용량이 든다). 자료는 모두 가상이다.
/// 결과는 %TEMP%\songeul-e2e-live\report.md에 남긴다.
/// </summary>
[Collection("Wpf")]
public sealed class LiveEndToEndTests
{
    private static readonly string? Engine = Environment.GetEnvironmentVariable("SONGEUL_E2E_ENGINE");

    internal sealed record Student(string Number, int No, string Name, string Leaf, string Weather, string Feeling);

    internal static readonly Student[] Students =
    [
        new("2101", 1, "김가상", "둥글고 가장자리가 톱니 모양이다", "맑고 바람이 조금 불었다", "식물이 빛 쪽으로 자라는 것이 신기했다"),
        new("2102", 2, "이가상", "길쭉하고 끝이 뾰족하다", "흐리고 습했다", "잎맥이 생각보다 촘촘해서 놀랐다"),
        new("2103", 3, "박가상", "손바닥처럼 다섯 갈래로 갈라져 있다", "비가 온 뒤라 땅이 젖어 있었다", "같은 나무에서도 잎 크기가 달랐다"),
        new("2104", 4, "최가상", "하트 모양이고 표면이 매끈하다", "햇빛이 강하고 더웠다", "다음에는 뿌리도 관찰하고 싶다"),
    ];

    // 학습지 칸(쪽 비율). 1쪽: 반·번호·이름, 문항 1. 2쪽: 문항 2. 3쪽: 문항 3, 확인 서명(이름).
    private static readonly NormalizedRect ClassBox = new(0.55, 0.08, 0.4, 0.04), NumberBox = new(0.55, 0.13, 0.4, 0.04), NameBox = new(0.55, 0.18, 0.4, 0.04);
    private static readonly NormalizedRect IdPrivacy = new(0.53, 0.07, 0.44, 0.16), SignPrivacy = new(0.04, 0.83, 0.7, 0.08);

    [Fact]
    public async Task Three_page_worksheets_go_from_scan_to_exports_with_a_real_engine()
    {
        if (Engine is not string engineName) return;
        var kind = Enum.Parse<EngineKind>(engineName, ignoreCase: true);
        var dir = Path.Combine(Path.GetTempPath(), "songeul-e2e-live");
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        var report = new StringBuilder($"# 가상 3쪽 학습지 종단 검증 ({DateTime.Now:yyyy-MM-dd HH:mm}, 엔진 {kind})\n\n");
        var problems = new List<string>();

        // 1. 명단
        var db = new Database(Path.Combine(dir, "app.db"));
        db.Migrate();
        var term = new Term(2026, 2);
        var roster = new RosterRepository(db);
        roster.AddTerm(term);
        roster.Apply(term, RosterDiff.Compute([], Students.Select(s =>
            new IncomingRosterRow(new ValidRosterRow(2, s.Number, s.Name, 2, 1, s.No, null, false), "2-1")).ToList()), RosterApplyOptions.None);

        // 2. 과제: 학생당 3쪽, 식별 칸·개인정보 영역, 쪽마다 문항 하나
        var dialogs = new FakeDialogs();
        var work = Path.Combine(dir, "work");
        var main = MainViewModel.Create(db, dialogs, work, Path.Combine(dir, "secrets"));
        main.Assignments.Term = term;
        main.Assignments.NewCommand.Execute(null);
        main.Assignments.Name = "식물 관찰 학습지";
        main.Assignments.AssignedOn = new DateTime(2026, 9, 10);
        main.Assignments.PagesPerSubmission = 3;
        main.Assignments.FixedGrade = 2;
        main.Assignments.Classes.Single().Selected = true;
        main.Assignments.AddRegion(RegionKind.ClassNo, 0, ClassBox);
        main.Assignments.AddRegion(RegionKind.StudentNumber, 0, NumberBox);
        main.Assignments.AddRegion(RegionKind.Name, 0, NameBox);
        main.Assignments.AddRegion(RegionKind.Privacy, 0, IdPrivacy);
        main.Assignments.AddRegion(RegionKind.Privacy, 2, SignPrivacy);
        main.Assignments.SaveCommand.Execute(null);
        Assert.Null(main.Assignments.Problem);
        var a = main.Assignments.Selected!;
        var questions = new[]
        {
            new QuestionSpec("잎 모양", null, null, new QuestionArea(0, new NormalizedRect(0.04, 0.28, 0.92, 0.21))),
            new QuestionSpec("관찰 날씨", null, null, new QuestionArea(1, new NormalizedRect(0.04, 0.08, 0.92, 0.21))),
            new QuestionSpec("느낀 점", null, "식물 관찰 소감", new QuestionArea(2, new NormalizedRect(0.04, 0.08, 0.92, 0.21))),
        };
        var repo = new AssignmentRepository(db);
        a = new Assignment(a.Id, a.Term, a.Name, a.AssignedOn, a.ClassLabels, new AssignmentSettings(3, 2, a.Settings.Regions, questions));
        repo.Update(a);

        // 3. 가상 학습지: 박가상(셋째)은 2쪽을 빠뜨려 따로 스캔한다.
        var src = Path.Combine(dir, "src");
        var pngs = new List<string>();
        string? latePage = null;
        foreach (var s in Students)
        {
            var pages = Sheet(s);
            for (var p = 0; p < 3; p++)
            {
                var path = Path.Combine(src, $"{s.Number}-{p + 1}.png");
                SyntheticText.Page(path, pages[p]);
                if (s.Number == "2103" && p == 1) latePage = Path.ChangeExtension(path, ".jpg");
                else pngs.Add(path);
            }
        }
        SyntheticText.Page(latePage!, Sheet(Students[2])[1]);
        var bundle = Path.Combine(src, "묶음.pdf");
        RedactedPdfWriter.Write(pngs, bundle);
        foreach (var p in pngs) File.Delete(p);

        main.ScanImport.Assignment = a;
        dialogs.OpenPaths = [bundle];
        await main.ScanImport.ImportFilesCommand.ExecuteAsync(null);
        Assert.Equal(11, main.ScanImport.PageCount);
        // 빠진 쪽 때문에 묶음이 밀린다: 최가상 1쪽에서 새 제출 건을 시작한다.
        main.ScanImport.ToggleStartsSubmissionCommand.Execute(main.ScanImport.Submissions[2].Pages[2]);
        Assert.Equal([3, 3, 2, 3], main.ScanImport.Submissions.Select(x => x.Pages.Count));
        dialogs.OpenPaths = [latePage!];
        await main.ScanImport.ImportFilesCommand.ExecuteAsync(null);
        main.ScanImport.AttachTargetIndex = 3;
        main.ScanImport.AttachSlot = 2;
        main.ScanImport.ToggleAttachCommand.Execute(main.ScanImport.Submissions.Last().Pages.Single());
        Assert.Equal([3, 3, 3, 3], main.ScanImport.Submissions.Select(x => x.Pages.Count));
        Assert.All(main.ScanImport.Submissions, x => Assert.Null(x.Warning));
        Assert.Equal(latePage, main.ScanImport.Submissions[2].Pages[1].SourcePath);
        report.Append("- 스캔: 묶음 PDF 11쪽 + 나중에 찾은 1쪽. 경계 바로잡기와 2쪽 자리 붙이기 뒤 4명 × 3쪽.\n");

        // 4. PC 안 학생 연결
        main.Linking.Assignment = a;
        main.Linking.Refresh();
        await main.Linking.RecognizeAllCommand.ExecuteAsync(null);
        var linked = main.Linking.Rows.Select(r => r.Linked?.StudentNumber).ToList();
        report.Append($"- 학생 연결: {string.Join(", ", main.Linking.Rows.Select(r => $"{r.Index}건 → {r.Linked?.StudentNumber ?? "?"} ({r.Status})"))}\n");
        foreach (var r in main.Linking.Rows.Where(r => r.Status != LinkStatus.Auto))
            problems.Add($"제출 건 {r.Index} 자동 연결 안 됨: {r.Status} {r.Note}");
        Assert.Equal(Students.Select(s => s.Number), linked);

        // 5. 개인정보 제거: 1쪽 식별 칸, 3쪽 서명 자리가 하얗게
        main.Ocr.Assignment = a;
        await main.Ocr.PrepareRedactionsCommand.ExecuteAsync(null);
        foreach (var row in main.Ocr.Pages)
        {
            var rects = row.PageInSubmission switch { 1 => [IdPrivacy], 3 => new[] { SignPrivacy }, _ => [] };
            Assert.Equal(rects, row.Redaction!.AppliedRects);
            foreach (var r in rects) Assert.True(AllWhite(row.Redaction.RedactedPath!, r), $"{row.Title} 제거 영역이 하얗지 않음");
        }
        main.Ocr.ApproveAllCommand.Execute(null);
        Assert.All(main.Ocr.Pages, p => Assert.True(p.CanSend));
        report.Append("- 개인정보 제거: 12쪽 모두 정한 자리만 흰색, 모두 승인.\n");

        // 6. 실제 OCR
        main.Ocr.SelectedEngine = main.Ocr.EngineOptions.Single(o => o.Kind == kind);
        await main.Ocr.CheckAccountCommand.ExecuteAsync(null);
        Assert.True(main.Ocr.AccountProblem is null, main.Ocr.AccountProblem);
        main.Ocr.DataUseChecked = true;
        main.Ocr.ConfirmDataUseCommand.Execute(null);
        var started = DateTime.Now;
        await main.Ocr.StartNewRunCommand.ExecuteAsync(null);
        report.Append($"- OCR: {main.Ocr.SelectedModel?.Label ?? "기본 모델"}, {(DateTime.Now - started).TotalMinutes:0.0}분. 상태: {main.Ocr.StatusMessage} {main.Ocr.Problem}\n\n");

        // 7. 문항별 답과 외부로 나간 글에 이름이 없는지
        var overview = new SubmissionOverview(repo, new LinkRepository(db), new OcrRepository(db), roster, new ReviewRepository(db));
        var infos = overview.Load(a);
        report.Append("| 학생 | 문항 | 기대 | OCR | 판정 |\n|---|---|---|---|---|\n");
        foreach (var info in infos)
        {
            var s = Students.Single(x => x.Number == info.Student?.StudentNumber);
            var answers = info.FinalAnswers();
            foreach (var (label, expected) in new[] { ("잎 모양", s.Leaf), ("관찰 날씨", s.Weather), ("느낀 점", s.Feeling) })
            {
                var got = answers.GetValueOrDefault(label) ?? "(없음)";
                var ok = Norm(got) == Norm(expected);
                report.Append($"| {s.Number} | {label} | {expected} | {got.Replace("\n", " ")} | {(ok ? "일치" : "다름")} |\n");
                if (!ok) problems.Add($"{s.Number} {label}: 기대 '{expected}', OCR '{got}'");
            }
            foreach (var r in info.Results.Values)
                foreach (var name in Students.Select(x => x.Name).Concat(Students.Select(x => x.Number)))
                    if (r.Result.FullText.Contains(name, StringComparison.Ordinal))
                        problems.Add($"외부 OCR 결과에 '{name}'이(가) 보임(제거 실패 의심): {s.Number}");
        }

        // 8. 출력: XLSX(과제), HWPX(학생별 누적), 학생 조회 답
        main.Accumulate.Term = term;
        main.Accumulate.Assignment = a;
        dialogs.SavePath = Path.Combine(dir, "과제결과.xlsx");
        main.Accumulate.ExportAssignmentXlsxCommand.Execute(null);
        Assert.True(File.Exists(dialogs.SavePath), main.Accumulate.Problem);
        using (var x = SpreadsheetDocument.Open(dialogs.SavePath, false))
        {
            var cells = x.WorkbookPart!.WorksheetParts.SelectMany(w => w.Worksheet!.Descendants<Cell>()).Select(c => c.InnerText).ToList();
            foreach (var s in Students) Assert.Contains(s.Number, cells);
            Assert.Contains("느낀 점", cells);
        }
        dialogs.SavePath = Path.Combine(dir, "누적.hwpx");
        await main.Accumulate.ExportCumulativeHwpxCommand.ExecuteAsync(null);
        report.Append($"\n- 출력: 과제결과.xlsx, 누적.hwpx {(File.Exists(dialogs.SavePath) ? "만듦" : "실패 " + main.Accumulate.Problem)}\n");
        if (!File.Exists(dialogs.SavePath)) problems.Add("HWPX 출력 실패: " + main.Accumulate.Problem);
        var lookup = StudentLookupService.Answers(a, infos.Single(i => i.Student?.StudentNumber == "2103"));
        report.Append($"- 학생 조회 답(2103): {string.Join(" / ", lookup.Select(l => $"{l.Question}: {l.Answer}"))}\n");
        Assert.Equal(["잎 모양", "관찰 날씨", "느낀 점"], lookup.Select(l => l.Question));

        report.Append($"\n## 문제 {problems.Count}건\n").Append(string.Concat(problems.Select(p => $"- {p}\n")));
        File.WriteAllText(Path.Combine(dir, "report.md"), report.ToString(), new UTF8Encoding(true));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>한 학생의 3쪽(쪽마다 칸 목록).</summary>
    internal static List<(double, double, double, double, string, bool)>[] Sheet(Student s) =>
    [
        [
            (0.06, 0.04, 0.5, 0.04, "식물 관찰 학습지 (1/3)", false),
            (ClassBox.X, ClassBox.Y, ClassBox.Width, ClassBox.Height, "2학년 ( 1 )반", true),
            (NumberBox.X, NumberBox.Y, NumberBox.Width, NumberBox.Height, $"학번 {s.Number}", true),
            (NameBox.X, NameBox.Y, NameBox.Width, NameBox.Height, $"이름 {s.Name}", true),
            (0.06, 0.30, 0.88, 0.035, "1. 관찰한 식물의 잎 모양을 쓰시오.", false),
            (0.06, 0.35, 0.88, 0.06, s.Leaf, true),
        ],
        [
            (0.06, 0.04, 0.5, 0.04, "식물 관찰 학습지 (2/3)", false),
            (0.06, 0.10, 0.88, 0.035, "2. 관찰한 날의 날씨를 쓰시오.", false),
            (0.06, 0.15, 0.88, 0.06, s.Weather, true),
        ],
        [
            (0.06, 0.04, 0.5, 0.04, "식물 관찰 학습지 (3/3)", false),
            (0.06, 0.10, 0.88, 0.035, "3. 관찰하며 느낀 점을 쓰시오.", false),
            (0.06, 0.15, 0.88, 0.06, s.Feeling, true),
            (0.06, 0.85, 0.6, 0.04, $"확인한 학생 이름 {s.Name}", true),
        ],
    ];

    private static string Norm(string s) => string.Concat(s.Where(char.IsLetterOrDigit));

    private static bool AllWhite(string png, NormalizedRect r)
    {
        var (w, h, bgra) = Redactor.DecodeUpright(png);
        for (var y = (int)Math.Ceiling(r.Y * h) + 1; y < (int)((r.Y + r.Height) * h) - 1; y += 3)
            for (var x = (int)Math.Ceiling(r.X * w) + 1; x < (int)((r.X + r.Width) * w) - 1; x += 3)
            {
                var i = (y * w + x) * 4;
                if (bgra[i] < 250 || bgra[i + 1] < 250 || bgra[i + 2] < 250) return false;
            }
        return true;
    }
}
