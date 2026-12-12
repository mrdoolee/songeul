using Songeul.Core.Assignments;

namespace Songeul.Infrastructure.Recognition;

/// <summary>
/// 교사가 끌어서 지정한 문항 자리에서 맨 윗줄(보통 인쇄된 문항 제목)을 PC 안에서 읽는다.
/// 외부로 보내지 않는다. 읽지 못하면 null(교사가 직접 적는다).
/// </summary>
public sealed class QuestionTitleReader(TextLineRecognizer recognizer)
{
    private const byte InkThreshold = 140;
    private const int MinLineHeight = 8;
    private const double MinConfidence = 0.7;
    private const int MaxLength = 40;

    public string? ReadTitle(string imagePath, NormalizedRect rect)
    {
        var area = FieldImageCropper.Crop(imagePath, rect);
        if (FirstTextLine(area) is not GrayImage line) return null;
        // 표 선은 이미 지웠다. Clean은 줄 높이에 비해 긴 세로 획(ㅣ 등)을 표 선으로 지우므로 쓰지 않는다.
        var text = recognizer.Recognize(FieldImageCropper.ToLine(TrimToInk(line)));
        var title = Tidy(text.Text);
        return title.Length == 0 || text.Confidence < MinConfidence ? null : title;
    }

    /// <summary>
    /// 표 선을 지운 뒤 잉크가 있는 행이 이어지는 띠 중 첫 번째(너무 얇은 얼룩·선 잔여는 건너뛴다)를 자른다.
    /// 띠 사이 작은 틈(글자 안 빈 줄)은 같은 줄로 본다. 없으면 null.
    /// </summary>
    public static GrayImage? FirstTextLine(GrayImage area)
    {
        var pixels = FieldImageCropper.RemoveRuleLines(area);
        int w = area.Width, h = area.Height;
        var minInk = Math.Max(2, (int)(w * 0.004));
        var gap = 3;
        var inked = new bool[h];
        for (var y = 0; y < h; y++)
        {
            var count = 0;
            for (var x = 0; x < w && count < minInk; x++)
                if (pixels[y * w + x] < InkThreshold) count++;
            inked[y] = count >= minInk;
        }

        var start = -1;
        var lastInk = -1;
        for (var y = 0; y <= h; y++)
        {
            var ink = y < h && inked[y];
            if (ink)
            {
                if (start < 0) start = y;
                lastInk = y;
                continue;
            }
            // 한글 받침 위 빈 줄처럼 글자 안 틈은 지금까지 높이에 비례해 넘긴다(줄 사이 간격은 그보다 넓다).
            if (start < 0 || y - lastInk <= Math.Max(gap, (lastInk - start + 1) * 0.35) && y < h) continue;
            var height = lastInk - start + 1;
            if (height >= MinLineHeight)
            {
                var top = Math.Max(0, start - 2);
                var bottom = Math.Min(h - 1, lastInk + 2);
                return new GrayImage(w, h, pixels).Crop(0, top, w, bottom - top + 1);
            }
            start = -1;
        }
        return null;
    }

    /// <summary>잉크 경계로 자르고 둘레에 여백을 붙인다.</summary>
    private static GrayImage TrimToInk(GrayImage line)
    {
        const int padding = 4;
        int w = line.Width, h = line.Height, minX = w, maxX = -1, minY = h, maxY = -1;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (line.Pixels[y * w + x] >= InkThreshold) continue;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        if (maxX < 0) return line;
        var cropped = line.Crop(minX, minY, maxX - minX + 1, maxY - minY + 1);
        int pw = cropped.Width + padding * 2, ph = cropped.Height + padding * 2;
        var padded = Enumerable.Repeat((byte)255, pw * ph).ToArray();
        for (var y = 0; y < cropped.Height; y++)
            Array.Copy(cropped.Pixels, y * cropped.Width, padded, (y + padding) * pw + padding, cropped.Width);
        return new GrayImage(pw, ph, padded);
    }

    /// <summary>앞뒤 공백·문장 부호를 다듬고 너무 길면 줄인다.</summary>
    public static string Tidy(string text)
    {
        var t = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.', ',', ':', '·', '-', '_');
        return t.Length > MaxLength ? t[..MaxLength].TrimEnd() : t;
    }
}
