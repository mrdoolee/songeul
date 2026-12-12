using Songeul.Core.Assignments;
using Songeul.Core.Matching;
using Songeul.Core.Scans;

namespace Songeul.Infrastructure.Recognition;

public sealed record FieldRead(RegionKind Kind, int PageIndex, string RawText, double Confidence);

/// <summary>Conflicts: 같은 종류 칸이 여러 개일 때 서로 다른 값이 읽힌 경우(자동 연결 금지).</summary>
public sealed record SubmissionReading(IdFieldReading Reading, IReadOnlyList<FieldRead> Fields, IReadOnlyList<string>? Conflicts = null);

/// <summary>제출 건의 식별 칸(개인정보 영역 제외)을 PC 안에서 읽어 대조용 값으로 바꾼다.</summary>
public interface ISubmissionReader
{
    SubmissionReading Read(Assignment assignment, IReadOnlyList<ScanPage> pages);
}

public sealed class IdFieldReader(TextLineRecognizer recognizer) : ISubmissionReader
{
    public SubmissionReading Read(Assignment assignment, IReadOnlyList<ScanPage> pages)
    {
        // 제거본·OCR과 같은 쪽 순서(묶음 순서, 붙인 쪽은 정한 자리)를 그대로 쓴다.
        var ordered = pages;
        var fields = new List<FieldRead>();
        foreach (var region in assignment.Settings.Regions.Where(r => r.Kind != RegionKind.Privacy))
        {
            if (region.PageIndex >= ordered.Count) continue;
            var line = FieldImageCropper.ToLine(FieldImageCropper.Clean(FieldImageCropper.Crop(ordered[region.PageIndex].WorkingPath, region.Rect)));
            var text = recognizer.Recognize(line);
            fields.Add(new FieldRead(region.Kind, region.PageIndex, text.Text, text.Confidence));
        }

        var conflicts = new List<string>();

        // 같은 종류 칸에서 읽은 값이 모두 같아야 한다. 다르면 첫 값을 쓰되 충돌로 남긴다.
        T? Agreed<T>(RegionKind kind, string label, Func<string, T?> parse)
        {
            var values = fields.Where(f => f.Kind == kind).Select(f => parse(f.RawText)).Where(v => v is not null).Select(v => v!).ToList();
            var distinct = values.Distinct().ToList();
            if (distinct.Count > 1) conflicts.Add($"{label} 칸끼리 값이 다릅니다: {string.Join(", ", distinct)}");
            return values.Count > 0 ? values[0] : default;
        }

        var studentNumber = Agreed(RegionKind.StudentNumber, "학번", FieldParser.StudentNumber);
        var name = Agreed(RegionKind.Name, "이름", FieldParser.Name);
        var classNo = Agreed<int?>(RegionKind.ClassNo, "반", t => FieldParser.SmallNumber(t, RegionKind.ClassNo));
        var number = Agreed<int?>(RegionKind.Number, "번호", t => FieldParser.SmallNumber(t, RegionKind.Number));
        var grade = assignment.Settings.FixedGrade
                    ?? Agreed<int?>(RegionKind.Grade, "학년", t => FieldParser.SmallNumber(t, RegionKind.Grade))
                    // "2학년 ( 3 )반"처럼 반 칸에 학년이 인쇄·기재된 경우에만 학년으로 쓴다.
                    ?? Agreed<int?>(RegionKind.ClassNo, "학년", FieldParser.MarkedGrade);

        return new SubmissionReading(new IdFieldReading(studentNumber, grade, classNo, number, name), fields, conflicts);
    }
}
