using System.Globalization;

namespace Songeul.Core.Roster;

public static class RosterValidator
{
    public static RosterValidationResult Validate(IEnumerable<RosterRow> rows, StudentNumberRule rule)
    {
        var candidates = new List<ValidRosterRow>();
        var issues = new List<RosterIssue>();

        foreach (var raw in rows)
        {
            var sn = Clean(raw.StudentNumber);
            var name = Clean(raw.Name);
            var gradeText = Clean(raw.Grade);
            var classText = Clean(raw.ClassNo);
            var numberText = Clean(raw.Number);
            var label = Clean(raw.ClassLabel);

            if (sn is null && name is null && gradeText is null && classText is null && numberText is null && label is null)
                continue;

            if (name is null)
            {
                issues.Add(Error(raw.SourceRow, RosterIssueKind.MissingName, "이름이 비어 있습니다."));
                continue;
            }

            var hasAllParts = gradeText is not null && classText is not null && numberText is not null;
            int? grade = ParsePositive(gradeText);
            int? classNo = ParsePositive(classText);
            int? number = ParsePositive(numberText);

            string studentNumber;
            bool composed;
            if (sn is not null)
            {
                if (!sn.All(char.IsAsciiDigit))
                {
                    issues.Add(Error(raw.SourceRow, RosterIssueKind.InvalidNumber, $"학번 '{sn}'에 숫자가 아닌 글자가 있습니다."));
                    continue;
                }
                studentNumber = sn;
                composed = false;

                if (grade is int g && classNo is int c && number is int n && TryCompose(rule, g, c, n, out var expected) && expected != sn)
                    issues.Add(Warning(raw.SourceRow, RosterIssueKind.StudentNumberMismatch,
                        $"학번 {sn}이 학년·반·번호로 만든 {expected}와 다릅니다. 학번 열 값을 사용합니다."));
            }
            else if (!hasAllParts)
            {
                issues.Add(Error(raw.SourceRow, RosterIssueKind.MissingIdentity, "학번 또는 학년·반·번호가 모두 있어야 합니다."));
                continue;
            }
            else if (grade is int g && classNo is int c && number is int n && TryCompose(rule, g, c, n, out var made))
            {
                studentNumber = made;
                composed = true;
            }
            else
            {
                issues.Add(Error(raw.SourceRow, RosterIssueKind.InvalidNumber,
                    $"학년·반·번호({gradeText}·{classText}·{numberText})로 학번을 만들 수 없습니다."));
                continue;
            }

            if (raw.StudentNumberLeadingZeroUncertain)
                issues.Add(Warning(raw.SourceRow, RosterIssueKind.LeadingZeroUncertain,
                    $"학번 {studentNumber}이 숫자 셀이라 앞자리 0이 빠졌을 수 있습니다."));

            candidates.Add(new ValidRosterRow(raw.SourceRow, studentNumber, name, grade, classNo, number, label, composed));
        }

        var duplicates = candidates.GroupBy(r => r.StudentNumber, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g)
            .ToHashSet();
        foreach (var dup in duplicates)
            issues.Add(Error(dup.SourceRow, RosterIssueKind.DuplicateStudentNumber, $"학번 {dup.StudentNumber}이 여러 행에 있습니다."));

        var valid = candidates.Where(r => !duplicates.Contains(r)).ToList();
        return new RosterValidationResult(valid, issues.OrderBy(i => i.SourceRow).ToList());
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static int? ParsePositive(string? text)
        => text is not null && text.All(char.IsAsciiDigit) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;

    private static bool TryCompose(StudentNumberRule rule, int g, int c, int n, out string result)
    {
        try
        {
            result = rule.Compose(g, c, n);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            result = "";
            return false;
        }
    }

    private static RosterIssue Error(int row, RosterIssueKind kind, string message) => new(row, kind, true, message);
    private static RosterIssue Warning(int row, RosterIssueKind kind, string message) => new(row, kind, false, message);
}
