using Songeul.Core.Assignments;
using Songeul.Core.Domain;
using Songeul.Core.Submissions;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Export;

/// <summary>표 한 장(XLSX 시트 하나). 모든 칸은 텍스트로 쓴다(학번 앞 0·줄바꿈 보존).</summary>
public sealed record ExportTable(string Name, IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows);

/// <summary>HWPX 학생 구획: 제목(학번 이름), 표, 덧붙일 문단.</summary>
public sealed record StudentSection(RosterEntry Student, string Heading, IReadOnlyList<string> TableHeader, IReadOnlyList<IReadOnlyList<string>> TableRows, IReadOnlyList<string> Paragraphs);

/// <summary>누적 한 줄: 학생의 한 과제에서 공통 누적 항목에 연결한 문항 답.</summary>
public sealed record CumulativeEntry(
    RosterEntry Student,
    Assignment Assignment,
    string Common,
    string Label,
    string Answer,
    SubmissionInfo Submission,
    Guid PageId);

/// <summary>과제별·누적 결과를 표와 학생 구획으로 만든다. 교사 수정값을 반영하고 현재 제출본만 쓴다.</summary>
public static class ResultExport
{
    public const string Submitted = "제출";
    public const string WaitingOcr = "제출(OCR 대기)";
    public const string NotSubmitted = "미제출";

    /// <summary>학생 정렬: 학급 → 번호 → 학번.</summary>
    public static IEnumerable<RosterEntry> Ordered(IEnumerable<RosterEntry> students)
        => students.OrderBy(s => s.ClassLabel, StringComparer.Ordinal).ThenBy(s => s.Number ?? int.MaxValue).ThenBy(s => s.StudentNumber, StringComparer.Ordinal);

    public static IReadOnlyList<string> QuestionLabels(Assignment a, IReadOnlyList<SubmissionInfo> infos)
    {
        var labels = a.Settings.Questions.Select(q => q.Label).ToList();
        if (labels.Count > 0) return labels;
        // 문항을 정하지 않은 과제: 내보내는 현재 제출본에서만 추가 문항 이름을 찾는다(이전·미정 제출본의 이름은 넣지 않음).
        foreach (var info in infos.Where(i => i.Student is not null && i.Verdict.Role == SubmissionRole.Current))
            foreach (var label in info.FinalAnswers().Keys)
                if (!labels.Contains(label, StringComparer.Ordinal)) labels.Add(label);
        return labels;
    }

    /// <summary>학생의 현재 제출본(없으면 연결된 가장 나중 제출본, 그것도 없으면 null).</summary>
    public static SubmissionInfo? CurrentFor(RosterEntry s, IReadOnlyList<SubmissionInfo> infos)
        => infos.FirstOrDefault(i => i.Student?.StudentId == s.StudentId && i.Verdict.Role == SubmissionRole.Current)
           ?? infos.LastOrDefault(i => i.Student?.StudentId == s.StudentId);

    /// <summary>제출: 현재 제출본이 처리됨(연결·쪽 수·모든 쪽 OCR 완료). 그 밖에 낸 건이 있으면 확인 중, 없으면 미제출.</summary>
    public static string StatusOf(SubmissionInfo? info)
        => info is null ? NotSubmitted
            : info.Verdict.Role == SubmissionRole.Current && info.Verdict.Folder == ArchiveFolder.Done ? Submitted
            : WaitingOcr;

    /// <summary>확정된 결과로 쓸 수 있는 제출본(현재 제출본이면서 처리됨).</summary>
    public static bool Final(SubmissionInfo info) => info.Student is not null && info.Verdict.Role == SubmissionRole.Current && info.Verdict.Folder == ArchiveFolder.Done;

    /// <summary>과제별 표: 대상 학생당 한 행.</summary>
    public static ExportTable AssignmentTable(Assignment a, IReadOnlyList<RosterEntry> targets, IReadOnlyList<SubmissionInfo> infos)
    {
        var labels = QuestionLabels(a, infos);
        var header = new List<string> { "학번", "이름", "학급", "제출 상태" };
        header.AddRange(labels);
        // 문항을 정한 과제는 정한 문항의 답만 내보낸다(전문에는 정하지 않은 문항의 글도 들어 있다).
        var withFullText = a.Settings.Questions.Count == 0;
        if (withFullText) header.Add("전문");
        var rows = new List<IReadOnlyList<string>>();
        foreach (var s in Ordered(targets))
        {
            var info = CurrentFor(s, infos);
            var answers = info?.FinalAnswers() ?? new Dictionary<string, string>();
            var row = new List<string> { s.StudentNumber, s.Name, s.ClassLabel, StatusOf(info) };
            row.AddRange(labels.Select(l => answers.GetValueOrDefault(l) ?? ""));
            if (withFullText) row.Add(info?.FinalFullText() ?? "");
            rows.Add(row);
        }
        return new ExportTable(Sheet(a.Name), header, rows);
    }

    /// <summary>학생을 정하지 못한 제출 건 표(분류안됨 확인용).</summary>
    public static ExportTable UnsortedTable(IReadOnlyList<SubmissionInfo> infos)
        => new("분류안됨", ["제출 건", "이유", "작업 사본"],
            infos.Where(i => i.Student is null).Select(i => (IReadOnlyList<string>)[i.Index.ToString(System.Globalization.CultureInfo.InvariantCulture), i.Verdict.Reason ?? "", i.Group.Pages[0].WorkingPath]).ToList());

    public static IReadOnlyList<StudentSection> AssignmentSections(Assignment a, IReadOnlyList<RosterEntry> targets, IReadOnlyList<SubmissionInfo> infos)
    {
        var labels = QuestionLabels(a, infos);
        return Ordered(targets).Select(s =>
        {
            var info = CurrentFor(s, infos);
            var answers = info?.FinalAnswers() ?? new Dictionary<string, string>();
            var rows = labels.Select(l => (IReadOnlyList<string>)[l, answers.GetValueOrDefault(l) ?? ""]).ToList();
            var paragraphs = new List<string> { $"{a.Name} · {a.AssignedOn:yyyy-MM-dd} · {StatusOf(info)}" };
            if (a.Settings.Questions.Count == 0 && info?.FinalFullText() is { Length: > 0 } full) paragraphs.Add(full);
            return new StudentSection(s, $"{s.StudentNumber} {s.Name}", ["문항", "답"], rows, paragraphs);
        }).ToList();
    }

    /// <summary>학기 누적: 과제 날짜순으로 공통 누적 항목에 연결한 문항 답을 모은다.</summary>
    public static IReadOnlyList<CumulativeEntry> Cumulative(IReadOnlyList<(Assignment Assignment, IReadOnlyList<SubmissionInfo> Infos)> assignments)
    {
        var entries = new List<CumulativeEntry>();
        foreach (var (a, infos) in assignments.OrderBy(x => x.Assignment.AssignedOn))
        {
            var mapped = a.Settings.Questions.Where(q => q.Common is not null).ToList();
            if (mapped.Count == 0) continue;
            foreach (var info in infos.Where(Final))
            {
                var answers = info.FinalAnswers();
                foreach (var q in mapped)
                    if (answers.TryGetValue(q.Label, out var answer))
                    {
                        var page = info.Group.Pages.FirstOrDefault(p => info.Results.TryGetValue(p.Id, out var r) && r.Result.Items.Any(i => i.Source == q.Label)
                                                                     || info.Edits.Any(e => e.PageId == p.Id && e.Label == q.Label))
                                   ?? info.Group.Pages[0];
                        entries.Add(new CumulativeEntry(info.Student!, a, q.Common!, q.Label, answer, info, page.Id));
                    }
            }
        }
        return entries;
    }

    /// <summary>누적 표: 학생·과제당 한 행, 누적 항목은 열(한 과제에서 같은 항목이 여럿이면 줄바꿈으로 잇는다).</summary>
    public static ExportTable CumulativeTable(IReadOnlyList<CumulativeEntry> entries, IReadOnlyList<RosterEntry> students)
    {
        var order = Ordered(students).Select((s, i) => (s.StudentId, i)).ToDictionary(x => x.StudentId, x => x.i);
        var commons = entries.Select(e => e.Common).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var rows = entries
            .GroupBy(e => (e.Student.StudentId, e.Assignment.Id))
            .Select(g => g.ToList())
            .OrderBy(g => order.GetValueOrDefault(g[0].Student.StudentId, int.MaxValue))
            .ThenBy(g => g[0].Assignment.AssignedOn).ThenBy(g => g[0].Assignment.Name, StringComparer.Ordinal)
            .Select(g =>
            {
                var e = g[0];
                var row = new List<string> { e.Student.StudentNumber, e.Student.Name, e.Student.ClassLabel,
                    e.Assignment.AssignedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), e.Assignment.Name };
                row.AddRange(commons.Select(c => string.Join("\n", g.Where(x => x.Common == c).Select(x => x.Answer))));
                return (IReadOnlyList<string>)row;
            })
            .ToList();
        return new ExportTable("누적", ["학번", "이름", "학급", "날짜", "과제", .. commons], rows);
    }

    public static IReadOnlyList<StudentSection> CumulativeSections(IReadOnlyList<CumulativeEntry> entries, IReadOnlyList<RosterEntry> students)
        => Ordered(students)
            .Select(s => (s, list: entries.Where(e => e.Student.StudentId == s.StudentId).OrderBy(e => e.Assignment.AssignedOn).ToList()))
            .Where(x => x.list.Count > 0)
            .Select(x => new StudentSection(x.s, $"{x.s.StudentNumber} {x.s.Name}", ["날짜", "과제", "누적 관찰 문항", "답"],
                x.list.Select(e => (IReadOnlyList<string>)[e.Assignment.AssignedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), e.Assignment.Name, e.Common, e.Answer]).ToList(),
                []))
            .ToList();

    /// <summary>시트 이름: 금지 문자·XML에 못 쓰는 글자·앞뒤 작은따옴표 제거, 예약어(History) 피함, 31자(이모지 등 두 칸 글자를 가르지 않음).</summary>
    public static string Sheet(string name, string suffix = "")
    {
        var cleaned = new string(Xlsx.TableXlsxWriter.XmlSafe(name).Select(c => "[]:*?/\\".Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().Trim('\'').Trim();
        if (cleaned.Length == 0) cleaned = "과제";
        if (string.Equals(cleaned, "History", StringComparison.OrdinalIgnoreCase)) cleaned += "_";
        var max = 31 - suffix.Length;
        if (cleaned.Length > max)
            cleaned = cleaned[..(char.IsHighSurrogate(cleaned[max - 1]) ? max - 1 : max)].TrimEnd('\'');
        return cleaned + suffix;
    }
}
