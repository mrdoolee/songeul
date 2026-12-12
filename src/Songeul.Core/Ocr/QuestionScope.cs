using Songeul.Core.Assignments;

namespace Songeul.Core.Ocr;

/// <summary>
/// OCR이 읽어 온 문항 가운데 교사가 4단계에서 정한 문항만 고른다. 문항을 정하지 않은 과제는 읽은 문항을 모두 쓴다.
/// 이름이 글자 그대로 같을 때만 그 문항으로 본다(비슷한 이름을 짐작해 다른 문항의 답을 섞지 않는다).
/// 저장된 OCR 결과는 바꾸지 않고 검토·내보내기에서 읽을 때 고른다(문항을 나중에 더 정하면 그 답도 나온다).
/// </summary>
public static class QuestionScope
{
    /// <summary>그 쪽에서 읽은 이 이름의 문항을 쓰는가.</summary>
    public static bool Includes(IReadOnlyList<QuestionSpec> questions, int pageIndex, string label)
        => questions.Count == 0 || ForPage(questions, pageIndex).Any(q => string.Equals(q.Label, label, StringComparison.Ordinal));

    /// <summary>그 쪽에서 읽을 문항: 다른 쪽에 자리를 정한 문항만 뺀다.</summary>
    public static IEnumerable<QuestionSpec> ForPage(IReadOnlyList<QuestionSpec> questions, int pageIndex)
        => questions.Where(q => q.Area is null || q.Area.PageIndex == pageIndex);

    /// <summary>
    /// 엔진이 정한 문항 하나를 같은 이름으로 여러 번 나눠 적었으면 한 답으로 잇는다(저장하기 전에 한 번. 앞뒤 공백은 무시).
    /// 파서가 " (2)"를 붙인 것만 잇고, 학습지에 인쇄된 "… (2)"는 그대로 둔다.
    /// </summary>
    public static OcrPageResult JoinRepeats(OcrPageResult result, IReadOnlyList<QuestionSpec> questions)
    {
        bool Chosen(string label) => questions.Any(q => string.Equals(q.Label, label, StringComparison.Ordinal));
        var items = new List<OcrItem>();
        foreach (var item in result.Items)
        {
            var name = item.Source.Trim();
            if (!Chosen(name))
            {
                // 앱이 붙인 표시 이름이 정한 문항과 같으면 비켜 준다(교사가 그 문항에 직접 적는 값과 겹치지 않게).
                var label = item.Label;
                while (item.SourceLabel is not null && Chosen(label)) label += " (다른 답)";
                items.Add(item with { Label = label });
                continue;
            }
            var at = items.FindIndex(i => i.Label == name && i.SourceLabel is null);
            if (at < 0)
            {
                items.Add(item with { Label = name, SourceLabel = null });
                continue;
            }
            var text = items[at].Text.Length == 0 ? item.Text : item.Text.Length == 0 ? items[at].Text : items[at].Text + "\n" + item.Text;
            items[at] = items[at] with { Text = text, Illegible = items[at].Illegible || item.Illegible };
        }
        return result with { Items = items };
    }
}
