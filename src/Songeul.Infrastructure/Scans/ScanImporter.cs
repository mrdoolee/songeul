using System.Globalization;
using Songeul.Core.Assignments;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Scans;

public sealed record ImportFailure(string Path, string Reason);

public sealed record ImportResult(IReadOnlyList<ScanPage> Imported, IReadOnlyList<ImportFailure> Failed, IReadOnlyList<string> AlreadyImported);

/// <summary>
/// 원본 JPG·PDF를 과제의 처리전 폴더로 가져온다. 원본은 읽기만 하고, 사본 이름은
/// {순번 4자리}_{원본 이름}[_p{쪽 3자리}].{jpg|png}. 같은 이름이 있으면 (2), (3)을 붙인다.
/// </summary>
public sealed class ScanImporter(AssignmentRepository repo)
{
    private static readonly string[] JpgExtensions = [".jpg", ".jpeg"];
    private const string PdfExtension = ".pdf";

    // 같은 과제에 동시에 가져와도 순번이 겹치지 않도록 과제별로 한 번에 하나만 가져온다.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, object> Locks = new();

    public ImportResult Import(Assignment assignment, AssignmentPaths paths, IReadOnlyList<string> sources, bool force = false)
    {
        lock (Locks.GetOrAdd(assignment.Id, _ => new object()))
            return ImportLocked(assignment, paths, sources, force);
    }

    private ImportResult ImportLocked(Assignment assignment, AssignmentPaths paths, IReadOnlyList<string> sources, bool force)
    {
        Directory.CreateDirectory(paths.Pending);
        Directory.CreateDirectory(paths.Done);
        Directory.CreateDirectory(paths.Unsorted);

        var existing = repo.Pages(assignment.Id);
        var known = existing.Select(p => p.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sequence = existing.Count == 0 ? 0 : existing.Max(p => p.Sequence);

        var imported = new List<ScanPage>();
        var failed = new List<ImportFailure>();
        var skipped = new List<string>();

        foreach (var source in Expand(sources, failed))
        {
            if (!force && known.Contains(source))
            {
                skipped.Add(source);
                continue;
            }
            var created = new List<string>();
            try
            {
                var pages = Path.GetExtension(source).ToLowerInvariant() == PdfExtension
                    ? ImportPdf(assignment, paths, source, sequence, created)
                    : [ImportJpg(assignment, paths, source, sequence + 1, created)];
                repo.AddPages(pages);
                imported.AddRange(pages);
                sequence += pages.Count;
                known.Add(source);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                                           or System.Runtime.InteropServices.COMException or Microsoft.Data.Sqlite.SqliteException)
            {
                // 이번 원본으로 만든 사본은 기록 없이 남지 않도록 지운다.
                foreach (var path in created)
                {
                    try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                failed.Add(new ImportFailure(source, Reason(ex)));
            }
        }
        return new ImportResult(imported, failed, skipped);
    }

    private static IEnumerable<string> Expand(IReadOnlyList<string> sources, List<ImportFailure> failed)
    {
        foreach (var raw in sources)
        {
            var path = Path.GetFullPath(raw);
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path)
                             .Where(IsSupported)
                             .OrderBy(f => Path.GetFileName(f), StringComparer.CurrentCultureIgnoreCase))
                    yield return file;
            }
            else if (!File.Exists(path))
                failed.Add(new ImportFailure(path, "파일을 찾을 수 없습니다."));
            else if (!IsSupported(path))
                failed.Add(new ImportFailure(path, "JPG 또는 PDF 파일만 가져올 수 있습니다."));
            else
                yield return path;
        }
    }

    private static bool IsSupported(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == PdfExtension || JpgExtensions.Contains(ext);
    }

    private static ScanPage ImportJpg(Assignment a, AssignmentPaths paths, string source, int sequence, List<string> created)
    {
        RequireSignature(source, [0xFF, 0xD8, 0xFF], "JPG 파일이 아니거나 손상되었습니다.");
        var target = UniquePath(paths.Pending, $"{Seq(sequence)}_{Path.GetFileNameWithoutExtension(source)}", ".jpg");
        File.Copy(source, target, overwrite: false);
        created.Add(target);
        return new ScanPage(Guid.NewGuid(), a.Id, sequence, source, null, target, false);
    }

    private static List<ScanPage> ImportPdf(Assignment a, AssignmentPaths paths, string source, int lastSequence, List<string> created)
    {
        RequireSignature(source, "%PDF-"u8.ToArray(), "PDF 파일이 아니거나 손상되었습니다.");
        using var scratch = new Ocr.Engines.ScratchFolder("songeul-pdf-");
        var temp = scratch.Path;
        try
        {
            var rendered = PdfPageRenderer.RenderToPng(source, Path.Combine(temp, "{0}.png"));
            if (rendered.Count == 0) throw new InvalidDataException("PDF에 쪽이 없습니다.");
            var stem = Path.GetFileNameWithoutExtension(source);
            var pages = new List<ScanPage>();
            for (var i = 0; i < rendered.Count; i++)
            {
                var sequence = lastSequence + i + 1;
                var target = UniquePath(paths.Pending,
                    $"{Seq(sequence)}_{stem}_p{(i + 1).ToString("000", CultureInfo.InvariantCulture)}", ".png");
                File.Move(rendered[i], target);
                created.Add(target);
                pages.Add(new ScanPage(Guid.NewGuid(), a.Id, sequence, source, i, target, false));
            }
            return pages;
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }

    private static void RequireSignature(string path, byte[] signature, string message)
    {
        Span<byte> head = stackalloc byte[signature.Length];
        using var stream = File.OpenRead(path);
        if (stream.ReadAtLeast(head, signature.Length, throwOnEndOfStream: false) < signature.Length || !head.SequenceEqual(signature))
            throw new InvalidDataException(message);
    }

    private static string UniquePath(string dir, string stem, string ext)
    {
        var path = Path.Combine(dir, stem + ext);
        for (var n = 2; File.Exists(path) || Directory.Exists(path); n++)
            path = Path.Combine(dir, $"{stem}({n}){ext}");
        return path;
    }

    private static string Reason(Exception ex) => ex switch
    {
        Microsoft.Data.Sqlite.SqliteException => "가져온 쪽을 저장하지 못했습니다. 과제가 삭제되었거나 다른 창에서 사용 중일 수 있습니다.",
        _ when string.IsNullOrWhiteSpace(ex.Message) => "파일을 읽거나 변환하지 못했습니다.",
        System.Runtime.InteropServices.COMException => "PDF를 열거나 렌더링하지 못했습니다. 파일이 손상되었을 수 있습니다.",
        _ => ex.Message,
    };

    private static string Seq(int sequence) => sequence.ToString("0000", CultureInfo.InvariantCulture);
}
