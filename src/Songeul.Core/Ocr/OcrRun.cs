using Songeul.Core.Assignments;

namespace Songeul.Core.Ocr;

/// <summary>
/// 쪽 하나의 개인정보 제거본 상태. Code는 외부로 보내는 파일 이름(무작위 임시 코드).
/// AppliedRects는 제거본을 만들 때 지운 영역 전체, ExtraRects는 교사가 더한 영역.
/// ApprovedSha는 교사가 보고 승인한 제거본 파일 내용의 SHA-256(승인 전이면 null). 보낼 때 파일 내용이 이 값과 같아야 한다.
/// 제거본을 다시 만들면 새 경로에 쓰고 승인을 푼다. Held는 전송 보류.
/// </summary>
public sealed record PageRedaction(
    Guid PageId,
    Guid AssignmentId,
    string Code,
    IReadOnlyList<NormalizedRect> ExtraRects,
    IReadOnlyList<NormalizedRect> AppliedRects,
    string? RedactedPath,
    string? ApprovedSha,
    bool Held)
{
    public bool Approved => ApprovedSha is not null;
}

public sealed record OcrRun(Guid Id, Guid AssignmentId, OcrRunSettings Settings, OcrRunStatus Status, string? PauseReason, DateTime CreatedAt);

public sealed record OcrRunPage(
    Guid RunId,
    Guid PageId,
    int Order,
    OcrPageState State,
    int Retries,
    DateTime? NextAttemptAt,
    string? Error,
    OcrPageResult? Result,
    OcrUsage? Usage);

/// <summary>쪽별 가장 최근 성공 결과와 그 결과를 만든 실행 설정.</summary>
public sealed record PageOcrResult(Guid PageId, Guid RunId, OcrRunSettings Settings, OcrPageResult Result, OcrUsage? Usage, DateTime FinishedAt);
