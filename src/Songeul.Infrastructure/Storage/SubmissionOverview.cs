using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Matching;
using Songeul.Core.Ocr;
using Songeul.Core.Scans;
using Songeul.Core.Submissions;

namespace Songeul.Infrastructure.Storage;

/// <summary>제출 건 하나의 현재 모습: 쪽, 학생 연결, 현재 제출본 여부, 보관 위치, 쪽별 OCR 결과와 교사 수정.</summary>
public sealed record SubmissionInfo(
    int Index,
    SubmissionGroup Group,
    SubmissionLink? Link,
    RosterEntry? Student,
    SubmissionVerdict Verdict,
    IReadOnlyDictionary<Guid, PageOcrResult> Results,
    IReadOnlyDictionary<Guid, OcrPageState> OcrStates,
    IReadOnlyList<AnswerEdit> Edits)
{
    /// <summary>교사가 정한 문항. 비어 있으면 읽은 문항을 모두 쓴다.</summary>
    public IReadOnlyList<QuestionSpec> Questions { get; init; } = [];

    public Guid FirstPageId => Group.Key;

    /// <summary>정한 문항인데 그 쪽 OCR 결과에 없고 교사가 적지도 않은 것.</summary>
    public IReadOnlyList<string> MissingLabels(Guid pageId)
        => UnreadLabels(pageId).Where(l => !Edits.Any(e => e.PageId == pageId && e.Label == l)).ToList();

    /// <summary>
    /// 정한 문항인데 OCR 결과에 없어 그 쪽에서 교사가 적을 것. 자리를 정한 문항은 그 쪽에서,
    /// 자리를 정하지 않은 문항은 모든 쪽에서 빠졌을 때 마지막 쪽에서 본다. OCR 전이면 비어 있다.
    /// </summary>
    public IReadOnlyList<string> UnreadLabels(Guid pageId)
    {
        var index = Group.Pages.ToList().FindIndex(p => p.Id == pageId);
        if (index < 0 || !Results.ContainsKey(pageId)) return [];
        var last = index == Group.Pages.Count - 1 && Group.Pages.All(p => Results.ContainsKey(p.Id));
        return Questions
            .Where(q => q.Area is { } area ? area.PageIndex == index && !Read(pageId, q.Label)
                : Edits.Any(e => e.PageId == pageId && e.Label == q.Label) ? !Read(pageId, q.Label)
                : last && !Group.Pages.Any(p => Read(p.Id, q.Label) || Edits.Any(e => e.PageId == p.Id && e.Label == q.Label)))
            .Select(q => q.Label).ToList();
    }

    private bool Read(Guid pageId, string label) => Results.TryGetValue(pageId, out var r) && r.Result.Items.Any(i => i.Source == label);

    /// <summary>문항 이름 → 최종 답(교사 수정 우선). 쪽 순서대로 모으고 같은 문항이 여러 쪽에 있으면 줄바꿈으로 잇는다.</summary>
    public IReadOnlyDictionary<string, string> FinalAnswers()
    {
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var page in Group.Pages)
        {
            var edits = Edits.Where(e => e.PageId == page.Id && e.Label.Length > 0).ToDictionary(e => e.Label, e => e.Text, StringComparer.Ordinal);
            var items = Results.TryGetValue(page.Id, out var r) ? r.Result.Items : [];
            // 문항을 정했으면 나눠 적은 답도 그 문항 이름으로 잇는다.
            foreach (var item in items) Append(Questions.Count == 0 ? item.Label : item.Source, edits.TryGetValue(item.Label, out var edited) ? edited : item.Text);
            foreach (var (label, text) in edits.Where(e => items.All(i => i.Label != e.Key))) Append(label, text);
        }
        return answers;

        void Append(string label, string text)
            => answers[label] = answers.TryGetValue(label, out var prev) && prev.Length > 0 ? prev + "\n" + text : text;
    }

    /// <summary>쪽 순서대로 이은 전문(교사 수정 우선).</summary>
    public string FinalFullText() => string.Join("\n\n", Group.Pages.Select(p =>
        Edits.FirstOrDefault(e => e.PageId == p.Id && e.Label.Length == 0)?.Text
        ?? (Results.TryGetValue(p.Id, out var r) ? r.Result.FullText : "")));
}

/// <summary>과제의 제출 건 현황을 저장소들에서 모은다(검토·보관·내보내기·현황 전송이 함께 쓴다).</summary>
public sealed class SubmissionOverview(AssignmentRepository assignments, LinkRepository links, OcrRepository ocr, RosterRepository roster, ReviewRepository reviews)
{
    public IReadOnlyList<SubmissionInfo> Load(Assignment a)
    {
        var groups = PageGrouper.Group(assignments.Pages(a.Id), a.Settings.PagesPerSubmission);
        var linkMap = links.List(a.Id).ToDictionary(l => l.FirstPageId);
        var designations = links.Designations(a.Id);
        var students = roster.Load(a.Term).ToDictionary(e => e.StudentId);
        var results = ocr.LatestResults(a.Id);
        var states = ocr.LatestStates(a.Id);
        var edits = reviews.Edits(groups.SelectMany(g => g.Pages).Select(p => p.Id));

        var facts = groups.Select(g =>
        {
            linkMap.TryGetValue(g.Key, out var link);
            var allDone = g.Pages.All(p => results.ContainsKey(p.Id));
            var problem = g.Pages.Any(p => !results.ContainsKey(p.Id) && states.TryGetValue(p.Id, out var s) && s is OcrPageState.Failed or OcrPageState.Unknown);
            var manual = link?.StudentId is Guid sid && designations.TryGetValue(sid, out var chosen) && chosen == g.Key;
            var groupProblem = g.Warning ?? (g.Pages.Count != a.Settings.PagesPerSubmission ? "쪽 수가 과제 설정과 다릅니다. 묶음을 확인하세요." : null);
            // 현재 제출본 순위는 묶일 때의 첫 쪽(열쇠) 순서로 정한다. 나중에 찾은 1쪽을 앞에 붙여도 순위가 바뀌지 않는다.
            var keySequence = (g.Pages.FirstOrDefault(p => p.Id == g.Key) ?? g.Pages[0]).Sequence;
            return new SubmissionFacts(g.Key, keySequence, link?.StudentId, link?.Status, allDone, problem, manual, groupProblem);
        }).ToList();
        var verdicts = CurrentSubmission.Resolve(facts).ToDictionary(v => v.FirstPageId);

        return groups.Select((g, i) =>
        {
            linkMap.TryGetValue(g.Key, out var link);
            var student = link?.StudentId is Guid sid && link.Status is LinkStatus.Confirmed or LinkStatus.Auto ? students.GetValueOrDefault(sid) : null;
            var pageIds = g.Pages.Select(p => p.Id).ToHashSet();
            var (kept, keptEdits) = ChosenOnly(a.Settings.Questions, g, results, edits);
            return new SubmissionInfo(i + 1, g, link, student, verdicts[g.Key], kept,
                states.Where(kv => pageIds.Contains(kv.Key)).ToDictionary(), keptEdits) { Questions = a.Settings.Questions };
        }).ToList();
    }

    /// <summary>교사가 정한 문항의 결과와 수정만 남긴다(저장된 값은 그대로 둔다).</summary>
    private static (IReadOnlyDictionary<Guid, PageOcrResult> Results, IReadOnlyList<AnswerEdit> Edits) ChosenOnly(
        IReadOnlyList<QuestionSpec> questions, SubmissionGroup group, IReadOnlyDictionary<Guid, PageOcrResult> results, IReadOnlyList<AnswerEdit> edits)
    {
        var kept = new Dictionary<Guid, PageOcrResult>();
        var keptEdits = new List<AnswerEdit>();
        for (var i = 0; i < group.Pages.Count; i++)
        {
            var id = group.Pages[i].Id;
            var page = i;
            if (results.TryGetValue(id, out var r))
                kept[id] = r with { Result = r.Result with { Items = r.Result.Items.Where(x => QuestionScope.Includes(questions, page, x.Source)).ToList() } };
            // 읽은 문항의 수정은 그 문항을 쓸 때만, 읽지 못한 문항의 수정은 정한 이름일 때만 쓴다.
            var read = results.TryGetValue(id, out var all) ? all.Result.Items.Select(x => x.Label).ToHashSet(StringComparer.Ordinal) : [];
            var used = kept.TryGetValue(id, out var k) ? k.Result.Items.Select(x => x.Label).ToHashSet(StringComparer.Ordinal) : [];
            keptEdits.AddRange(edits.Where(e => e.PageId == id && (e.Label.Length == 0 || used.Contains(e.Label)
                || !read.Contains(e.Label) && QuestionScope.Includes(questions, page, e.Label))));
        }
        return (kept, keptEdits);
    }

    /// <summary>보관 계획: 제출 건별 판정대로 작업 사본 이동 목록을 만든다.</summary>
    public static IReadOnlyList<PlannedMove> PlanArchive(Assignment a, AssignmentPaths paths, IReadOnlyList<SubmissionInfo> infos)
        => FileArchiver.Plan(a, paths, infos.Select(i => i.Group).ToList(),
            infos.ToDictionary(i => i.FirstPageId, i => i.Verdict),
            infos.Where(i => i.Student is not null).ToDictionary(i => i.FirstPageId, i => i.Student!));
}
