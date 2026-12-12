using System.Text;
using System.Text.Json;
using Songeul.Core.Assignments;

namespace Songeul.Core.Ocr;

/// <summary>세 엔진이 함께 쓰는 출력 스키마, 지시문, 결과 해석.</summary>
public static class OcrSchema
{
    public const string IllegibleMark = "[판독 불가]";

    /// <summary>JSON Schema(additionalProperties false — Codex 요구).</summary>
    public const string Json = """
        {
          "type": "object",
          "properties": {
            "full_text": { "type": "string" },
            "items": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "label": { "type": "string" },
                  "text": { "type": "string" },
                  "illegible": { "type": "boolean" }
                },
                "required": ["label", "text", "illegible"],
                "additionalProperties": false
              }
            }
          },
          "required": ["full_text", "items"],
          "additionalProperties": false
        }
        """;

    /// <summary>
    /// 지시문. 학생 정보는 넣지 않는다(문항 이름·판독 규칙·문항 자리만). isCrop이면 페이지 일부를 읽는다고 알린다.
    /// pageIndex(제출 건 안 쪽 번호, 0부터)를 주면 다른 쪽에 자리를 정한 문항은 빼고 보낸다.
    /// </summary>
    public static string Instruction(IReadOnlyList<QuestionSpec> questions, bool isCrop, int? pageIndex = null)
    {
        var defined = questions.Count > 0;
        if (pageIndex is int page) questions = QuestionScope.ForPage(questions, page).ToList();
        var sb = new StringBuilder();
        sb.AppendLine(isCrop
            ? "이 이미지는 학습지 한 쪽의 일부입니다. 보이는 손글씨와 인쇄 글자를 읽기 순서대로 그대로 옮겨 적으세요."
            : "이 이미지는 학생이 손으로 답을 쓴 학습지 한 쪽입니다. 페이지 전체를 읽기 순서대로 그대로 옮겨 적으세요.");
        sb.AppendLine("- full_text: 페이지에 보이는 모든 글자(인쇄된 문항과 학생 답)를 읽기 순서대로 줄바꿈을 살려 적습니다.");
        // 문항을 정한 과제는 그 문항만 뽑는다. 교사가 끌어 지정한 박스는 거기 보이는 답을 모두 읽는다.
        sb.AppendLine(questions.Count > 0 && !isCrop
            ? "- items: 아래 ‘교사가 정한 문항’마다 하나씩만 적습니다. 목록에 없는 문항은 items에 넣지 않습니다(full_text에만 적습니다). 이 이미지에 보이지 않는 문항도 넣지 않습니다. label은 목록의 이름을 글자 그대로, text는 그 문항에 학생이 쓴 답만 적습니다."
            : "- items: 문항마다 하나씩, 읽기 순서대로. label은 인쇄된 문항 번호나 제목, text는 학생이 쓴 답만 적습니다.");
        sb.AppendLine($"- 읽을 수 없는 글자는 추측하지 말고 {IllegibleMark}로 적고, 그 문항의 illegible을 true로 합니다. 빈 답은 text를 빈 문자열로 둡니다.");
        sb.AppendLine("- 맞춤법을 고치거나 내용을 보태지 않습니다. 지워진 칸(흰 상자)은 무시합니다.");
        if (questions.Count > 0)
        {
            sb.AppendLine("교사가 정한 문항(이 이름을 label로 쓰세요):");
            foreach (var q in questions)
            {
                var line = string.IsNullOrWhiteSpace(q.Rule) ? $"- {q.Label}" : $"- {q.Label}: {q.Rule}";
                // 일부만 읽을 때는 쪽 기준 위치가 맞지 않으므로 알리지 않는다.
                if (!isCrop && q.Area is QuestionArea area) line += $" ({Where(area, pageIndex is null)})";
                sb.AppendLine(line);
            }
            if (!isCrop && questions.Any(q => q.Area is not null))
                sb.AppendLine("괄호 안 위치는 이미지 크기에 대한 비율입니다. 그 자리에 인쇄된 문항 제목 아래·옆에 학생이 쓴 답을 그 문항의 text로 적으세요.");
        }
        else if (defined)
        {
            sb.AppendLine("이 쪽에는 교사가 정한 문항이 없습니다. items는 빈 배열로 두고 full_text만 적으세요.");
        }
        sb.Append("JSON만 출력합니다.");
        return sb.ToString();
    }

    /// <summary>문항 자리를 "위에서 20~45%, 왼쪽에서 5~95%"처럼 적는다. withPage면 몇 쪽인지도 붙인다.</summary>
    private static string Where(QuestionArea area, bool withPage)
    {
        static int Pct(double v) => (int)Math.Round(v * 100);
        var r = area.Rect;
        var text = $"위에서 {Pct(r.Y)}~{Pct(r.Y + r.Height)}%, 왼쪽에서 {Pct(r.X)}~{Pct(r.X + r.Width)}%";
        return withPage ? $"{area.PageIndex + 1}쪽 {text}" : text;
    }

    /// <summary>엔진 출력 JSON을 해석한다. 형식이 맞지 않으면 null.</summary>
    public static OcrPageResult? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        json = StripFence(json.Trim());
        try
        {
            using var doc = JsonDocument.Parse(json);
            return FromElement(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static OcrPageResult? FromElement(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("full_text", out var full) || full.ValueKind != JsonValueKind.String) return null;
        if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return null;
        // 붙이는 "(2)"가 학습지에 인쇄된 이름과 겹치지 않게 한다.
        var printed = items.EnumerateArray()
            .Where(i => i.ValueKind == JsonValueKind.Object && i.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String)
            .Select(i => i.GetProperty("label").GetString()!).ToHashSet(StringComparer.Ordinal);
        var list = new List<OcrItem>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) return null;
            var label = item.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString()! : "";
            if (!item.TryGetProperty("text", out var t) || t.ValueKind != JsonValueKind.String) return null;
            var illegible = item.TryGetProperty("illegible", out var i) && i.ValueKind == JsonValueKind.True;
            // 같은 이름의 문항이 또 나오면 "(2)"를 붙여 수정·누적이 섞이지 않게 한다.
            // 저장할 때 적어 둔 원래 이름이 있으면 그대로 쓴다.
            var source = item.TryGetProperty("source_label", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            if (string.IsNullOrWhiteSpace(label))
            {
                source ??= "";
                label = $"문항 {list.Count + 1}";
            }
            var unique = label;
            for (var n = 2; list.Any(x => x.Label == unique) || (unique != label || source is not null) && printed.Contains(unique) && !Stored(item, unique); n++) unique = $"{label} ({n})";
            list.Add(new OcrItem(unique, t.GetString()!, illegible || t.GetString()!.Contains(IllegibleMark, StringComparison.Ordinal),
                source ?? (unique == label ? null : label)));
        }
        return new OcrPageResult(full.GetString()!, list);
    }

    /// <summary>저장된 항목이 자기 이름을 다시 만난 것(새로 붙인 이름이 아니다).</summary>
    private static bool Stored(JsonElement item, string label)
        => item.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String && l.GetString() == label;

    private static string StripFence(string text)
    {
        if (!text.StartsWith("```", StringComparison.Ordinal)) return text;
        var start = text.IndexOf('\n');
        var end = text.LastIndexOf("```", StringComparison.Ordinal);
        return start >= 0 && end > start ? text[(start + 1)..end].Trim() : text;
    }

    /// <summary>저장용 직렬화(엔진 출력과 같은 모양에, 앱이 이름을 만든 항목만 원래 이름을 더 적는다).</summary>
    public static string Serialize(OcrPageResult result) => JsonSerializer.Serialize(
        new { full_text = result.FullText, items = result.Items.Select(i => new { label = i.Label, text = i.Text, illegible = i.Illegible, source_label = i.SourceLabel }) },
        new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
}
