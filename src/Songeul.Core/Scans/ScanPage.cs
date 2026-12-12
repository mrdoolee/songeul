namespace Songeul.Core.Scans;

/// <summary>
/// 과제에 가져온 한 쪽. SourcePath는 원본(보존), WorkingPath는 처리전 폴더의 앱 사본.
/// SourcePageIndex는 묶음 PDF의 0부터 시작하는 쪽 번호(JPG면 null).
/// StartsSubmission: 교사가 이 쪽부터 새 제출 건을 시작하도록 지정.
/// AttachedTo: 나중에 가져온 누락 쪽을 붙일 기존 제출 건의 열쇠(묶일 때의 첫 쪽 id).
/// AttachedSlot: 붙일 자리(제출 건 안 몇 쪽째, 1부터). null이면 끝에 붙인다.
/// </summary>
public sealed record ScanPage(
    Guid Id,
    Guid AssignmentId,
    int Sequence,
    string SourcePath,
    int? SourcePageIndex,
    string WorkingPath,
    bool StartsSubmission,
    Guid? AttachedTo = null,
    int? AttachedSlot = null);

/// <summary>
/// 제출 건 하나. Key는 가져온 순서대로 묶일 때의 첫 쪽 id로, 누락 쪽을 앞자리에 붙여도 바뀌지 않는다
/// (학생 연결·OCR 결과·파일 정리가 이 열쇠로 제출 건을 찾는다).
/// </summary>
public sealed record SubmissionGroup(IReadOnlyList<ScanPage> Pages, string? Warning)
{
    public Guid Key { get; init; } = Pages[0].Id;
}

/// <summary>가져온 순서대로 학생당 고정 쪽수(1쪽 이상)씩 제출 건을 묶는다.</summary>
public static class PageGrouper
{
    public const string MissingPagesWarning = "쪽 수가 과제 설정보다 적습니다. 빠진 쪽이 있는지 확인하세요.";
    public const string TooManyPagesWarning = "붙인 쪽까지 쪽 수가 과제 설정보다 많습니다. 붙인 쪽을 확인하세요.";
    public const string MissingTargetWarning = "붙일 제출 건을 찾지 못했습니다. 다시 붙이세요.";
    public const string SlotConflictWarning = "같은 자리에 붙인 쪽이 둘 이상입니다. 붙인 쪽의 자리를 확인하세요.";

    /// <summary>
    /// 가져온 순서대로 묶은 뒤, 누락 쪽(AttachedTo)을 해당 제출 건의 정한 자리(AttachedSlot, 없으면 끝)에 넣는다.
    /// </summary>
    public static IReadOnlyList<SubmissionGroup> Group(IReadOnlyList<ScanPage> pages, int pagesPerSubmission)
    {
        // 붙인 쪽도 일단 가져온 순서대로 묶은 뒤 빼낸다. 그래야 다른 학생의 묶음이 밀리지 않는다.
        var attached = pages.Where(p => p.AttachedTo is not null).OrderBy(p => p.Sequence).ToList();
        var attachedIds = attached.Select(p => p.Id).ToHashSet();
        var groups = GroupSequential(pages, pagesPerSubmission)
            .Select(g =>
            {
                var rest = g.Pages.Where(p => !attachedIds.Contains(p.Id)).ToList();
                return rest.Count == g.Pages.Count ? g
                    : rest.Count == 0 ? null
                    : new SubmissionGroup(rest, rest.Count < pagesPerSubmission ? MissingPagesWarning : null) { Key = rest[0].Id };
            })
            .OfType<SubmissionGroup>()
            .ToList();
        // 자리를 정한 쪽을 먼저(자리 순), 그다음 끝에 붙일 쪽을 가져온 순서대로 넣는다.
        var conflicted = attached.Where(p => p.AttachedSlot is not null)
            .GroupBy(p => (p.AttachedTo, p.AttachedSlot)).Where(x => x.Count() > 1).Select(x => x.Key.AttachedTo).ToHashSet();
        foreach (var page in attached.OrderBy(p => p.AttachedSlot is null).ThenBy(p => p.AttachedSlot).ThenBy(p => p.Sequence))
        {
            var index = groups.FindIndex(g => g.Key == page.AttachedTo);
            if (index < 0)
            {
                groups.Add(new SubmissionGroup([page], MissingTargetWarning));
                continue;
            }
            var merged = groups[index].Pages.ToList();
            merged.Insert(page.AttachedSlot is int slot ? Math.Clamp(slot - 1, 0, merged.Count) : merged.Count, page);
            groups[index] = new SubmissionGroup(merged,
                conflicted.Contains(page.AttachedTo) ? SlotConflictWarning
                : merged.Count > pagesPerSubmission ? TooManyPagesWarning : merged.Count < pagesPerSubmission ? MissingPagesWarning : null)
            { Key = groups[index].Key };
        }
        return groups;
    }

    private static IReadOnlyList<SubmissionGroup> GroupSequential(IReadOnlyList<ScanPage> pages, int pagesPerSubmission)
    {
        if (pagesPerSubmission is < 1 or > Assignments.AssignmentSettings.MaxPagesPerSubmission) throw new ArgumentOutOfRangeException(nameof(pagesPerSubmission));
        var ordered = pages.OrderBy(p => p.Sequence).ToList();
        if (pagesPerSubmission == 1) return ordered.Select(p => new SubmissionGroup([p], null)).ToList();

        var groups = new List<SubmissionGroup>();
        var current = new List<ScanPage>();
        foreach (var page in ordered)
        {
            if (current.Count == pagesPerSubmission || (current.Count > 0 && page.StartsSubmission))
            {
                groups.Add(Close(current, pagesPerSubmission));
                current = [];
            }
            current.Add(page);
        }
        if (current.Count > 0) groups.Add(Close(current, pagesPerSubmission));
        return groups;
    }

    private static SubmissionGroup Close(List<ScanPage> pages, int pagesPerSubmission)
        => new(pages, pages.Count < pagesPerSubmission ? MissingPagesWarning : null);
}
