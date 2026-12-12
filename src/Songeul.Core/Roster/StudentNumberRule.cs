using System.Globalization;

namespace Songeul.Core.Roster;

/// <summary>
/// 학년·반·번호로 학번을 만드는 규칙. 반은 자릿수 채움 없음(0) 또는 2자리, 번호는 2자리 또는 3자리.
/// </summary>
public sealed record StudentNumberRule
{
    public static StudentNumberRule Default { get; } = new();

    public int ClassPad { get; }
    public int NumberPad { get; }

    public StudentNumberRule(int ClassPad = 0, int NumberPad = 2)
    {
        if (ClassPad is not (0 or 2)) throw new ArgumentOutOfRangeException(nameof(ClassPad), ClassPad, "반 자릿수는 없음(0) 또는 2만 지원합니다.");
        if (NumberPad is not (2 or 3)) throw new ArgumentOutOfRangeException(nameof(NumberPad), NumberPad, "번호 자릿수는 2 또는 3만 지원합니다.");
        this.ClassPad = ClassPad;
        this.NumberPad = NumberPad;
    }

    public string Compose(int grade, int classNo, int number)
    {
        if (grade < 1) throw new ArgumentOutOfRangeException(nameof(grade));
        if (classNo < 1) throw new ArgumentOutOfRangeException(nameof(classNo));
        if (number < 1) throw new ArgumentOutOfRangeException(nameof(number));

        var numberText = number.ToString(CultureInfo.InvariantCulture);
        if (numberText.Length > NumberPad) throw new ArgumentOutOfRangeException(nameof(number), number, $"번호가 {NumberPad}자리를 넘습니다.");

        var classText = classNo.ToString(CultureInfo.InvariantCulture);
        if (ClassPad > 0 && classText.Length > ClassPad) throw new ArgumentOutOfRangeException(nameof(classNo), classNo, $"반이 {ClassPad}자리를 넘습니다.");

        return grade.ToString(CultureInfo.InvariantCulture)
            + (ClassPad > 0 ? classText.PadLeft(ClassPad, '0') : classText)
            + numberText.PadLeft(NumberPad, '0');
    }
}
