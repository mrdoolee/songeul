using System.Text;

namespace Songeul.Core.Matching;

/// <summary>완성형 한글을 초성·중성·종성으로 나눈 뒤 계산하는 편집 거리.</summary>
public static class HangulDistance
{
    private const int SyllableBase = 0xAC00;
    private const int SyllableLast = 0xD7A3;

    public static int Compute(string a, string b)
    {
        var x = Decompose(a);
        var y = Decompose(b);
        var prev = new int[y.Count + 1];
        var curr = new int[y.Count + 1];
        for (var j = 0; j <= y.Count; j++) prev[j] = j;
        for (var i = 1; i <= x.Count; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= y.Count; j++)
            {
                var cost = x[i - 1] == y[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[y.Count];
    }

    private static List<int> Decompose(string text)
    {
        var tokens = new List<int>();
        foreach (var ch in text.Normalize(NormalizationForm.FormC))
        {
            if (ch is >= (char)SyllableBase and <= (char)SyllableLast)
            {
                var index = ch - SyllableBase;
                tokens.Add(0x10000 + index / 588);          // 초성
                tokens.Add(0x20000 + index % 588 / 28);     // 중성
                if (index % 28 != 0) tokens.Add(0x30000 + index % 28); // 종성
            }
            else
            {
                tokens.Add(ch);
            }
        }
        return tokens;
    }
}
