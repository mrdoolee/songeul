using System.Security.Cryptography;
using Songeul.Core.Assignments;
using Songeul.Core.Ocr;
using Songeul.Core.Scans;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Ocr;

/// <summary>
/// 쪽마다 개인정보 제거본을 만든다. 지울 영역 = 과제의 개인정보 영역(제출 건 안 쪽 번호가 같은 것) + 교사가 더한 영역.
/// 영역이 그대로면 이미 만든 제거본과 승인 상태를 유지하고, 바뀌면 새 파일로 다시 만들어 승인을 풀어 둔다
/// (승인한 파일 내용은 바뀌지 않는다). 제거본은 과제 폴더의 "제거본" 안에 무작위 임시 코드 이름으로 둔다.
/// </summary>
public sealed class RedactionService(OcrRepository repo)
{
    public const string FolderName = "제거본";

    public static IReadOnlyList<NormalizedRect> ExpectedRects(Assignment a, int indexInSubmission, IReadOnlyList<NormalizedRect> extra)
        => [.. a.Settings.Regions.Where(r => r.Kind == RegionKind.Privacy && r.PageIndex == indexInSubmission).Select(r => r.Rect), .. extra];

    /// <summary>제거본이 지금 설정과 맞는지(영역이 같고 파일이 있음).</summary>
    public static bool IsCurrent(PageRedaction? r, Assignment a, int indexInSubmission)
        => r?.RedactedPath is not null && File.Exists(r.RedactedPath)
           && r.AppliedRects.SequenceEqual(ExpectedRects(a, indexInSubmission, r.ExtraRects));

    /// <summary>
    /// 지금 보내도 되는 제거본인지 확인하고 보낼 바이트를 돌려준다. 승인·보류·현재 영역·승인한 파일 내용을 모두 본다.
    /// 문제가 있으면 Problem에 이유.
    /// </summary>
    public static (byte[]? Png, string? Problem) ReadForSending(PageRedaction? r, Assignment a, int indexInSubmission)
    {
        if (r is null) return (null, "개인정보 제거본이 없습니다.");
        if (r.Held) return (null, "교사가 전송을 보류한 쪽입니다.");
        if (!r.Approved) return (null, "개인정보 제거본을 승인하지 않았습니다.");
        if (!IsCurrent(r, a, indexInSubmission)) return (null, "개인정보 영역이 바뀌어 제거본을 다시 확인해야 합니다.");
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(r.RedactedPath!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, "제거본을 읽지 못했습니다: " + ex.Message);
        }
        return Sha(bytes) == r.ApprovedSha ? (bytes, null) : (null, "승인한 뒤 제거본 파일이 바뀌었습니다. 다시 확인하세요.");
    }

    public static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public PageRedaction Prepare(Assignment a, AssignmentPaths paths, ScanPage page, int indexInSubmission, IReadOnlyList<NormalizedRect>? extra = null)
    {
        var existing = repo.Redactions(a.Id).FirstOrDefault(r => r.PageId == page.Id);
        var extras = extra ?? existing?.ExtraRects ?? [];
        var expected = ExpectedRects(a, indexInSubmission, extras);
        if (existing is not null && extra is null && IsCurrent(existing, a, indexInSubmission)) return existing;

        var code = existing?.Code ?? NewCode();
        // 고칠 때마다 새 파일에 쓴다. 승인했던 파일 내용은 덮어쓰지 않는다.
        var outPath = Path.Combine(paths.Root, FolderName, $"{code}_{NewCode()[..6]}.png");
        Redactor.Redact(page.WorkingPath, expected, outPath);
        var saved = new PageRedaction(page.Id, a.Id, code, extras, expected, outPath, ApprovedSha: null, Held: existing?.Held ?? false);
        repo.SaveRedaction(saved);
        if (existing?.RedactedPath is string old && !string.Equals(old, outPath, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        return saved;
    }

    /// <summary>지금 파일 내용으로 승인한다(승인한 내용의 해시를 남긴다).</summary>
    public void SetApproved(PageRedaction r, bool approved)
    {
        string? sha = null;
        if (approved)
        {
            if (r.RedactedPath is null || !File.Exists(r.RedactedPath)) throw new InvalidOperationException("제거본 파일이 없습니다.");
            sha = Sha(File.ReadAllBytes(r.RedactedPath));
        }
        repo.SaveRedaction(r with { ApprovedSha = sha });
    }

    public void SetHeld(PageRedaction r, bool held) => repo.SaveRedaction(r with { Held = held });

    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    public static string NewCode()
    {
        Span<byte> bytes = stackalloc byte[10];
        RandomNumberGenerator.Fill(bytes);
        var chars = new char[10];
        for (var i = 0; i < chars.Length; i++) chars[i] = Alphabet[bytes[i] % Alphabet.Length];
        return new string(chars);
    }
}
