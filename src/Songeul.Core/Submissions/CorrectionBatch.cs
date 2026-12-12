using Songeul.Core.Matching;

namespace Songeul.Core.Submissions;

/// <summary>
/// 정정 목록의 한 항목. CurrentStudent는 지금 연결된 학생, Decision은 교사가 정한 새 학생(null이면 아직 안 정함).
/// Unresolved는 끝내 학생을 정하지 못해 분류안됨으로 둠. PulledIn은 다른 항목 때문에 목록에 들어온 건.
/// </summary>
public sealed record CorrectionItem(Guid FirstPageId, Guid? CurrentStudent, Guid? Decision, bool Unresolved, bool PulledIn)
{
    public bool Decided => Unresolved || Decision is not null;
}

public sealed record CorrectionPlan(IReadOnlyList<(Guid FirstPageId, Guid? StudentId)> Links, IReadOnlyList<(Guid StudentId, Guid FirstPageId)> Designations);

/// <summary>
/// 과제 하나의 학생 연결 정정을 모아 한 번에 적용한다. 정한 학생에게 이미 다른 제출 건이 있으면 그 건도 목록에 넣어
/// 함께 확인하게 한다(A→B, B→C …처럼 이어지는 정정). 한 학생에게 둘 이상 남으면 교사가 현재 제출본을 지정해야 한다.
/// </summary>
public sealed class CorrectionBatch
{
    private readonly Dictionary<Guid, Guid?> _linked;
    private readonly List<CorrectionItem> _items = [];
    private readonly Dictionary<Guid, Guid> _designations = [];

    /// <param name="linked">지금 연결 상태: 제출 건 첫 쪽 → 학생(연결 안 됨이면 null). 확정·자동 연결만 넣는다.</param>
    public CorrectionBatch(IReadOnlyDictionary<Guid, Guid?> linked) => _linked = new Dictionary<Guid, Guid?>(linked);

    public IReadOnlyList<CorrectionItem> Items => _items;

    /// <summary>제출 건의 학생을 바꾼다. null이면 아직 정하지 않은 채 목록에만 넣는다.</summary>
    public void Set(Guid firstPage, Guid? student)
    {
        Upsert(firstPage, i => i with { Decision = student, Unresolved = false, PulledIn = i.PulledIn && student is null });
        if (student is Guid s) PullInOthersOf(s, firstPage);
    }

    public void MarkUnresolved(Guid firstPage) => Upsert(firstPage, i => i with { Decision = null, Unresolved = true });

    public void Remove(Guid firstPage)
    {
        _items.RemoveAll(i => i.FirstPageId == firstPage);
        foreach (var (student, page) in _designations.ToList())
            if (page == firstPage) _designations.Remove(student);
    }

    public Guid? DesignationFor(Guid student) => _designations.TryGetValue(student, out var p) ? p : null;

    /// <summary>한 학생에게 제출 건이 둘 이상일 때 현재 제출본을 지정한다.</summary>
    public void Designate(Guid student, Guid firstPage) => _designations[student] = firstPage;

    private void Upsert(Guid firstPage, Func<CorrectionItem, CorrectionItem> change)
    {
        var index = _items.FindIndex(i => i.FirstPageId == firstPage);
        var item = index >= 0 ? _items[index] : new CorrectionItem(firstPage, _linked.GetValueOrDefault(firstPage), null, false, false);
        item = change(item);
        if (index >= 0) _items[index] = item;
        else _items.Add(item);
    }

    private void PullInOthersOf(Guid student, Guid except)
    {
        foreach (var (page, s) in _linked)
            if (s == student && page != except && _items.All(i => i.FirstPageId != page))
                _items.Add(new CorrectionItem(page, s, null, false, PulledIn: true));
    }

    /// <summary>정정 뒤 결과 연결: 목록 항목은 결정대로, 나머지는 그대로.</summary>
    public IReadOnlyDictionary<Guid, Guid?> Result()
    {
        var result = new Dictionary<Guid, Guid?>(_linked);
        foreach (var i in _items)
            if (i.Decided) result[i.FirstPageId] = i.Unresolved ? null : i.Decision;
        return result;
    }

    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        var undecided = _items.Count(i => !i.Decided);
        if (undecided > 0) problems.Add($"학생을 정하지 않은 제출 건이 {undecided}건 있습니다. 학생을 고르거나 분류안됨으로 두세요.");
        foreach (var student in StudentsNeedingDesignation())
        {
            var pages = Result().Where(kv => kv.Value == student).Select(kv => kv.Key).ToHashSet();
            if (!_designations.TryGetValue(student, out var chosen) || !pages.Contains(chosen))
                problems.Add("한 학생에게 제출 건이 둘 이상입니다. 현재 제출본을 지정하세요.");
        }
        return problems.Distinct().ToList();
    }

    /// <summary>이번 정정으로 학생이 정해졌고 그 학생에게 제출 건이 둘 이상인 경우(현재 제출본 지정이 필요한 학생).</summary>
    public IReadOnlyList<Guid> StudentsNeedingDesignation()
    {
        var touched = _items.Where(i => i.Decision is not null && !i.Unresolved).Select(i => i.Decision!.Value).ToHashSet();
        return Result().Where(kv => kv.Value is Guid s && touched.Contains(s)).GroupBy(kv => kv.Value!.Value)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
    }

    public CorrectionPlan Plan()
    {
        if (Problems().Count > 0) throw new InvalidOperationException("정정 목록에 해결하지 않은 문제가 있습니다.");
        var links = _items.Select(i => (i.FirstPageId, i.Unresolved ? null : i.Decision)).ToList();
        var designations = StudentsNeedingDesignation().Select(s => (s, _designations[s])).ToList();
        return new CorrectionPlan(links, designations);
    }

    public static LinkStatus StatusFor(Guid? student) => student is null ? LinkStatus.Unresolved : LinkStatus.Confirmed;
}
