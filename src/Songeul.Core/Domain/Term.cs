namespace Songeul.Core.Domain;

/// <summary>학년도·학기. 명단·과제·누적 기록·조회 링크의 범위.</summary>
public sealed record Term
{
    public int SchoolYear { get; }
    public int Semester { get; }

    public Term(int SchoolYear, int Semester)
    {
        if (SchoolYear is < 2000 or > 2100) throw new ArgumentOutOfRangeException(nameof(SchoolYear));
        if (Semester is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(Semester), "학기는 1 또는 2입니다.");
        this.SchoolYear = SchoolYear;
        this.Semester = Semester;
    }

    public override string ToString() => $"{SchoolYear}학년도 {Semester}학기";
}

/// <summary>한 학기 명단의 학생 한 명. StudentId는 학기 안에서 교사가 같은 학생으로 확인한 동안 유지된다.</summary>
public sealed record RosterEntry(
    Guid StudentId,
    Term Term,
    string StudentNumber,
    string Name,
    int? Grade,
    int? ClassNo,
    int? Number,
    string ClassLabel,
    DateOnly? EnrolledOn,
    DateOnly? WithdrawnOn);
