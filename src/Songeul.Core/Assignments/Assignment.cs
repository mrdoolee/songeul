using Songeul.Core.Domain;

namespace Songeul.Core.Assignments;

/// <summary>학습지 위 영역의 종류. Privacy는 외부 OCR 전에 지울 개인정보 영역.</summary>
public enum RegionKind { StudentNumber, Grade, ClassNo, Number, Name, Privacy }

/// <summary>쪽 이미지 크기에 대한 비율 좌표(0–1).</summary>
public sealed record NormalizedRect
{
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }

    public NormalizedRect(double X, double Y, double Width, double Height)
    {
        const double eps = 1e-9;
        if (X < 0 || Y < 0 || Width <= 0 || Height <= 0 || X + Width > 1 + eps || Y + Height > 1 + eps)
            throw new ArgumentOutOfRangeException(nameof(X), $"영역이 쪽 밖으로 나갑니다: ({X}, {Y}, {Width}, {Height})");
        this.X = X;
        this.Y = Y;
        this.Width = Width;
        this.Height = Height;
    }
}

public sealed record Region(RegionKind Kind, int PageIndex, NormalizedRect Rect);

/// <summary>학습지 위 문항 자리(제출 건 안 쪽 번호와 비율 좌표). OCR 지시문에 위치로 알려 준다.</summary>
public sealed record QuestionArea(int PageIndex, NormalizedRect Rect);

/// <summary>
/// 추출할 문항. Label은 문항 번호·제목, Rule은 판독 규칙(예: "숫자만", "O/X"),
/// Common은 이 문항을 연결할 누적 관찰 문항 이름(없으면 누적하지 않음), Area는 학습지 위 문항 자리(없으면 위치를 알리지 않음).
/// </summary>
public sealed record QuestionSpec(string Label, string? Rule, string? Common = null, QuestionArea? Area = null);

public sealed record AssignmentSettings
{
    /// <summary>학생당 쪽수의 최대값(소책자형 학습지까지).</summary>
    public const int MaxPagesPerSubmission = 10;

    /// <summary>학생당 쪽수: 1~MaxPagesPerSubmission(고정).</summary>
    public int PagesPerSubmission { get; }

    /// <summary>학습지에 인쇄된 학년. 식별 칸 대조 때 고정값으로 쓴다.</summary>
    public int? FixedGrade { get; }

    public IReadOnlyList<Region> Regions { get; }

    /// <summary>추출할 문항(읽기 순서). 비어 있으면 엔진이 인쇄된 문항 번호·제목을 그대로 쓴다.</summary>
    public IReadOnlyList<QuestionSpec> Questions { get; }

    public AssignmentSettings(int PagesPerSubmission, int? FixedGrade, IReadOnlyList<Region> Regions, IReadOnlyList<QuestionSpec>? Questions = null)
    {
        if (PagesPerSubmission is < 1 or > MaxPagesPerSubmission)
            throw new ArgumentOutOfRangeException(nameof(PagesPerSubmission), $"학생당 쪽수는 1~{MaxPagesPerSubmission}입니다.");
        if (FixedGrade is < 1) throw new ArgumentOutOfRangeException(nameof(FixedGrade));
        if (Regions.Any(r => r.PageIndex < 0 || r.PageIndex >= PagesPerSubmission))
            throw new ArgumentException("영역의 쪽 번호가 학생당 쪽수를 넘습니다.", nameof(Regions));
        if (Questions?.Any(q => q.Area is { } area && (area.PageIndex < 0 || area.PageIndex >= PagesPerSubmission)) == true)
            throw new ArgumentException("문항 자리의 쪽 번호가 학생당 쪽수를 넘습니다.", nameof(Questions));
        this.PagesPerSubmission = PagesPerSubmission;
        this.FixedGrade = FixedGrade;
        this.Regions = Regions;
        this.Questions = Questions ?? [];
    }
}

public sealed record Assignment(
    Guid Id,
    Term Term,
    string Name,
    DateOnly AssignedOn,
    IReadOnlyList<string> ClassLabels,
    AssignmentSettings Settings,
    string? FolderName = null);
