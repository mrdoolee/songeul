using System.Globalization;

namespace Songeul.Core.Roster;

public sealed record PrefixMapping(string Prefix, string ClassLabel);

public sealed record ClassAssignment(int SourceRow, string? ClassLabel, string? Problem);

/// <summary>학급 결정: 학급 열 → 학년·반 열 → 교사 지정 학번 앞자리(가장 긴 일치).</summary>
public static class ClassAssigner
{
    public static string LabelFor(int grade, int classNo)
        => grade.ToString(CultureInfo.InvariantCulture) + "-" + classNo.ToString(CultureInfo.InvariantCulture);

    public static IReadOnlyList<ClassAssignment> Assign(IReadOnlyList<ValidRosterRow> rows, IReadOnlyList<PrefixMapping> prefixes)
    {
        var ordered = prefixes
            .Where(p => !string.IsNullOrWhiteSpace(p.Prefix) && !string.IsNullOrWhiteSpace(p.ClassLabel))
            .OrderByDescending(p => p.Prefix.Trim().Length)
            .ToList();

        return rows.Select(row =>
        {
            if (!string.IsNullOrWhiteSpace(row.ClassLabel))
                return new ClassAssignment(row.SourceRow, row.ClassLabel.Trim(), null);
            if (row.Grade is int g && row.ClassNo is int c)
                return new ClassAssignment(row.SourceRow, LabelFor(g, c), null);
            var match = ordered.FirstOrDefault(p => row.StudentNumber.StartsWith(p.Prefix.Trim(), StringComparison.Ordinal));
            return match is not null
                ? new ClassAssignment(row.SourceRow, match.ClassLabel.Trim(), null)
                : new ClassAssignment(row.SourceRow, null, $"학번 {row.StudentNumber}의 학급을 정할 수 없습니다. 학급 열이나 학번 앞자리를 지정하세요.");
        }).ToList();
    }

    public static IReadOnlyList<string> ValidatePrefixes(IReadOnlyList<PrefixMapping> prefixes)
        => prefixes
            .Where(p => !string.IsNullOrWhiteSpace(p.Prefix))
            .GroupBy(p => p.Prefix.Trim(), StringComparer.Ordinal)
            .Where(g => g.Select(p => p.ClassLabel.Trim()).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(g => $"학번 앞자리 {g.Key}가 여러 학급({string.Join(", ", g.Select(p => p.ClassLabel.Trim()).Distinct())})에 지정되어 있습니다.")
            .ToList();
}
