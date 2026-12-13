using System.Text.Json.Nodes;
using Songeul.Core.Assignments;
using Songeul.Infrastructure.Ocr.Engines;

namespace Songeul.Infrastructure.Export;

/// <summary>
/// rhwp CLI(scaffold, 버전 고정)로 HWPX를 교사 PC에서 만든다. 학생별 구획을 담은 한 문서 또는 학생당 한 파일.
/// </summary>
public sealed class HwpxExporter(IProcessRunner runner, string? rhwpPath = null)
{
    public const string RhwpVersion = "0.9.1";

    /// <summary>실행 폴더의 tools\rhwp\rhwp.exe.</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "tools", "rhwp", "rhwp.exe");

    private string Exe => rhwpPath ?? DefaultPath;

    public bool Available => File.Exists(Exe);

    /// <summary>scaffold 명세: 제목, 학생마다 "■ 학번 이름" 제목 + 문단 + 표.</summary>
    public static JsonObject Spec(string title, IReadOnlyList<StudentSection> sections)
    {
        var blocks = new JsonArray();
        foreach (var s in sections)
        {
            blocks.Add(new JsonObject { ["type"] = "heading", ["level"] = 1, ["text"] = s.Heading });
            foreach (var p in s.Paragraphs.Take(1)) blocks.Add(Paragraph(p));
            if (s.TableRows.Count > 0)
            {
                var rows = new JsonArray(new JsonArray(s.TableHeader.Select(h => (JsonNode)JsonValue.Create(h)!).ToArray()));
                foreach (var r in s.TableRows) rows.Add(new JsonArray(r.Select(c => (JsonNode)JsonValue.Create(Clean(c))!).ToArray()));
                blocks.Add(new JsonObject { ["type"] = "table", ["cell_align"] = "left", ["rows"] = rows });
            }
            foreach (var p in s.Paragraphs.Skip(1)) blocks.Add(Paragraph(p));
        }
        return new JsonObject
        {
            ["version"] = "1",
            ["title"] = title,
            ["font"] = "맑은 고딕",
            ["outline_numbering"] = new JsonArray(new JsonObject { ["text"] = "■ " }),
            ["blocks"] = blocks,
        };
    }

    /// <summary>
    /// 표 하나짜리 문서 명세: 위에 문단(설명·범례)을 두고 표를 놓는다. landscape면 A4 가로(열이 많은 현황표용).
    /// </summary>
    public static JsonObject TableSpec(string title, ExportTable table, IReadOnlyList<string> notes, bool landscape)
    {
        var blocks = new JsonArray();
        foreach (var n in notes) blocks.Add(Paragraph(n));
        var rows = new JsonArray(new JsonArray(table.Header.Select(h => (JsonNode)JsonValue.Create(Clean(h))!).ToArray()));
        foreach (var r in table.Rows) rows.Add(new JsonArray(r.Select(c => (JsonNode)JsonValue.Create(Clean(c))!).ToArray()));
        blocks.Add(new JsonObject { ["type"] = "table", ["cell_align"] = "center", ["rows"] = rows });
        var spec = new JsonObject
        {
            ["version"] = "1",
            ["title"] = title,
            ["font"] = "맑은 고딕",
            ["blocks"] = blocks,
        };
        if (landscape) spec["page_size"] = new JsonObject { ["width_mm"] = 297, ["height_mm"] = 210 };
        return spec;
    }

    /// <summary>표 하나짜리 문서를 만든다. 실패하면 이유를 돌려준다.</summary>
    public async Task<string?> WriteTableAsync(string path, string title, ExportTable table, IReadOnlyList<string> notes, bool landscape, CancellationToken cancellation)
        => await RunAsync(TableSpec(title, table, notes, landscape), path, cancellation).ConfigureAwait(false);

    private static JsonObject Paragraph(string text) => new() { ["type"] = "paragraph", ["text"] = Clean(text) };

    private static string Clean(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>한 문서로 만든다. 실패하면 이유를 돌려준다.</summary>
    public async Task<string?> WriteOneAsync(string path, string title, IReadOnlyList<StudentSection> sections, CancellationToken cancellation)
        => await RunAsync(Spec(title, sections), path, cancellation).ConfigureAwait(false);

    /// <summary>학생당 한 파일(학번_이름_제목.hwpx)을 폴더에 만든다. 실패한 학생의 이유 목록을 돌려준다.</summary>
    public async Task<IReadOnlyList<string>> WritePerStudentAsync(string folder, string title, IReadOnlyList<StudentSection> sections, CancellationToken cancellation)
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ["폴더를 만들 수 없습니다: " + ex.Message];
        }
        var problems = new List<string>();
        foreach (var s in sections)
        {
            // 같은 이름이 있으면 덮어쓰지 않고 (2), (3)을 붙인다(교사가 한/글에서 고친 파일 보호).
            var stem = AssignmentFolders.SafeName($"{s.Student.StudentNumber}_{s.Student.Name}_{title}");
            var path = Path.Combine(folder, stem + ".hwpx");
            for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{stem}({n}).hwpx");
            if (await RunAsync(Spec(title, [s]), path, cancellation, overwrite: false).ConfigureAwait(false) is string problem)
                problems.Add($"{s.Heading}: {problem}");
        }
        return problems;
    }

    private async Task<string?> RunAsync(JsonObject spec, string output, CancellationToken cancellation, bool overwrite = true)
    {
        if (!Available) return "HWPX 변환기(rhwp)를 찾을 수 없습니다. 앱을 다시 설치하세요.";
        using var work = new ScratchFolder();
        var specPath = Path.Combine(work.Path, "spec.json");
        await File.WriteAllTextAsync(specPath, spec.ToJsonString(), cancellation).ConfigureAwait(false);
        var outPath = Path.Combine(work.Path, "out.hwpx");
        var result = await runner.RunAsync(Exe, ["scaffold", specPath, "--format", "hwpx", "-o", outPath, "--json"], null, work.Path,
            TimeSpan.FromMinutes(2), cancellation).ConfigureAwait(false);
        if (!result.Started) return "rhwp를 실행하지 못했습니다: " + result.StdErr;
        if (result.TimedOut) return "rhwp가 제한 시간 안에 끝나지 않았습니다.";
        if (result.ExitCode != 0 || !File.Exists(outPath)) return "rhwp 변환 실패: " + (result.StdErr.Trim().Length > 0 ? result.StdErr.Trim() : result.StdOut.Trim());
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.Copy(outPath, output, overwrite);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "저장하지 못했습니다(파일이 열려 있거나 쓸 수 없는 폴더일 수 있음): " + ex.Message;
        }
    }
}
