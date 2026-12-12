namespace Songeul.Core.Roster;

/// <summary>명단 XLSX에서 읽은 한 행. 셀 값은 트림 전 원문 문자열.</summary>
public sealed record RosterRow(
    int SourceRow,
    string? StudentNumber,
    string? Name,
    string? Grade,
    string? ClassNo,
    string? Number,
    string? ClassLabel,
    bool StudentNumberLeadingZeroUncertain = false);

public enum RosterIssueKind
{
    MissingName,
    MissingIdentity,
    InvalidNumber,
    DuplicateStudentNumber,
    PartialRow,
    StudentNumberMismatch,
    LeadingZeroUncertain,
}

public sealed record RosterIssue(int SourceRow, RosterIssueKind Kind, bool IsError, string Message);

public sealed record ValidRosterRow(
    int SourceRow,
    string StudentNumber,
    string Name,
    int? Grade,
    int? ClassNo,
    int? Number,
    string? ClassLabel,
    bool StudentNumberComposed);

public sealed record RosterValidationResult(IReadOnlyList<ValidRosterRow> Rows, IReadOnlyList<RosterIssue> Issues)
{
    public bool HasErrors => Issues.Any(i => i.IsError);
}
