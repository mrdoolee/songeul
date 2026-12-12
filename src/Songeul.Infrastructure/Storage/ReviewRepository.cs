using static Songeul.Infrastructure.Storage.SqlHelpers;

namespace Songeul.Infrastructure.Storage;

/// <summary>교사의 답안 수정. Label이 빈 문자열이면 전문 수정.</summary>
public sealed record AnswerEdit(Guid PageId, string Label, string Text, DateTime UpdatedAt);

/// <summary>교사가 고친 답안 저장소. OCR 결과는 그대로 두고 수정만 따로 둔다.</summary>
public sealed class ReviewRepository(Database db)
{
    public const string FullTextLabel = "";

    public IReadOnlyList<AnswerEdit> Edits(IEnumerable<Guid> pageIds)
    {
        var ids = pageIds.Select(p => p.ToString()).ToHashSet();
        if (ids.Count == 0) return [];
        using var c = db.Open();
        using var cmd = Command(c, null, "SELECT page_id, label, text, updated_at FROM answer_edits");
        using var r = cmd.ExecuteReader();
        var list = new List<AnswerEdit>();
        while (r.Read())
            if (ids.Contains(r.GetString(0)))
                list.Add(new AnswerEdit(Guid.Parse(r.GetString(0)), r.GetString(1), r.GetString(2),
                    DateTime.Parse(r.GetString(3), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind)));
        return list;
    }

    /// <summary>수정값을 저장한다. text가 null이면 그 수정을 지워 OCR 값으로 돌린다.</summary>
    public void Save(Guid pageId, string label, string? text)
    {
        using var c = db.Open();
        if (text is null)
            Run(c, null, "DELETE FROM answer_edits WHERE page_id = $p AND label = $l", ("$p", pageId.ToString()), ("$l", label));
        else
            Run(c, null, """
                INSERT INTO answer_edits (page_id, label, text, updated_at) VALUES ($p, $l, $t, $now)
                ON CONFLICT (page_id, label) DO UPDATE SET text = excluded.text, updated_at = excluded.updated_at
                """, ("$p", pageId.ToString()), ("$l", label), ("$t", text), ("$now", Now()));
    }
}
