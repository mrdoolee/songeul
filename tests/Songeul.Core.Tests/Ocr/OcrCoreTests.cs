using Songeul.Core.Assignments;
using Songeul.Core.Ocr;

namespace Songeul.Core.Tests.Ocr;

public class RetryPolicyTests
{
    [Fact]
    public void Rate_limit_retries_twice_then_pauses()
    {
        var f = new OcrFailure(OcrFailureKind.RateLimited, "429", TimeSpan.FromSeconds(5));
        Assert.Equal(RetryAction.Retry, RetryPolicy.Decide(f, 0).Action);
        Assert.Equal(TimeSpan.FromSeconds(5), RetryPolicy.Decide(f, 1).Delay);
        Assert.Equal(RetryAction.Pause, RetryPolicy.Decide(f, 2).Action);
    }

    [Fact]
    public void Rate_limit_without_hint_waits_default()
        => Assert.Equal(RetryPolicy.DefaultWait, RetryPolicy.Decide(new OcrFailure(OcrFailureKind.RateLimited, "429"), 0).Delay);

    [Fact]
    public void Wait_longer_than_a_minute_pauses()
        => Assert.Equal(RetryAction.Pause, RetryPolicy.Decide(new OcrFailure(OcrFailureKind.RateLimited, "429", TimeSpan.FromSeconds(61)), 0).Action);

    [Theory]
    [InlineData(OcrFailureKind.QuotaExceeded, RetryAction.Pause)]
    [InlineData(OcrFailureKind.Auth, RetryAction.Pause)]
    [InlineData(OcrFailureKind.Network, RetryAction.Pause)]
    [InlineData(OcrFailureKind.NoResponse, RetryAction.MarkUnknown)]
    [InlineData(OcrFailureKind.BadOutput, RetryAction.FailPage)]
    [InlineData(OcrFailureKind.Other, RetryAction.FailPage)]
    public void Failure_kinds_map_to_actions(OcrFailureKind kind, RetryAction expected)
        => Assert.Equal(expected, RetryPolicy.Decide(new OcrFailure(kind, "x"), 0).Action);
}

public class OcrSchemaTests
{
    [Fact]
    public void Parses_items_in_order()
    {
        var r = OcrSchema.TryParse("""{"full_text":"1. 답\n2. 답2","items":[{"label":"1","text":"산소","illegible":false},{"label":"2","text":"[판독 불가]","illegible":false}]}""");
        Assert.NotNull(r);
        Assert.Equal(["1", "2"], r.Items.Select(i => i.Label));
        Assert.False(r.Items[0].Illegible);
        Assert.True(r.Items[1].Illegible);
    }

    [Fact]
    public void Duplicate_labels_are_made_unique()
    {
        var r = OcrSchema.TryParse("""{"full_text":"","items":[{"label":"1","text":"a","illegible":false},{"label":"1","text":"b","illegible":false}]}""");
        Assert.Equal(["1", "1 (2)"], r!.Items.Select(i => i.Label));
    }

    [Fact]
    public void Parses_fenced_json()
        => Assert.NotNull(OcrSchema.TryParse("```json\n{\"full_text\":\"\",\"items\":[]}\n```"));

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"items":[]}""")]
    [InlineData("""{"full_text":"a","items":[{"label":"1"}]}""")]
    [InlineData("[]")]
    public void Rejects_bad_output(string json) => Assert.Null(OcrSchema.TryParse(json));

    [Fact]
    public void Serialize_round_trips()
    {
        var r = new OcrPageResult("전문\n둘째 줄", [new OcrItem("1", "답 \"따옴표\"", false), new OcrItem("2", "", true)]);
        var back = OcrSchema.TryParse(OcrSchema.Serialize(r));
        Assert.NotNull(back);
        Assert.Equal(r.FullText, back.FullText);
        Assert.Equal(r.Items, back.Items);
    }

    [Fact]
    public void Instruction_lists_questions_without_student_data()
    {
        var text = OcrSchema.Instruction([new QuestionSpec("1번", "숫자만"), new QuestionSpec("2번", null)], isCrop: false);
        Assert.Contains("- 1번: 숫자만", text);
        Assert.Contains("- 2번", text);
        Assert.Contains("페이지 전체", text);
        Assert.Contains("일부", OcrSchema.Instruction([], isCrop: true));
    }

    [Fact]
    public void Instruction_tells_where_each_question_is_and_skips_other_pages()
    {
        QuestionSpec[] questions =
        [
            new("탐구 질문", null, "탐구 질문", new QuestionArea(0, new NormalizedRect(0.05, 0.2, 0.9, 0.25))),
            new("가설", "한 문장", null, new QuestionArea(1, new NormalizedRect(0.1, 0.5, 0.8, 0.3))),
            new("소감", null),
        ];

        var all = OcrSchema.Instruction(questions, isCrop: false);
        Assert.Contains("- 탐구 질문 (1쪽 위에서 20~45%, 왼쪽에서 5~95%)", all);
        Assert.Contains("- 가설: 한 문장 (2쪽 위에서 50~80%, 왼쪽에서 10~90%)", all);
        Assert.Contains("- 소감\n", all.Replace("\r\n", "\n"));

        var first = OcrSchema.Instruction(questions, isCrop: false, pageIndex: 0);
        Assert.Contains("- 탐구 질문 (위에서 20~45%, 왼쪽에서 5~95%)", first);
        Assert.DoesNotContain("가설", first);
        Assert.Contains("- 소감", first);   // 자리를 정하지 않은 문항은 모든 쪽에 보낸다

        var crop = OcrSchema.Instruction(questions, isCrop: true);
        Assert.DoesNotContain("위에서", crop);   // 일부만 읽을 때는 위치를 알리지 않는다
    }

    [Fact]
    public void Instruction_limits_items_to_the_teachers_questions()
    {
        var chosen = OcrSchema.Instruction([new QuestionSpec("가설", null)], isCrop: false, pageIndex: 0);
        Assert.Contains("목록에 없는 문항은 items에 넣지 않습니다", chosen);
        Assert.DoesNotContain("label은 인쇄된 문항 번호나 제목", chosen);

        // 문항을 정하지 않으면 인쇄된 문항을 모두 읽는다.
        var automatic = OcrSchema.Instruction([], isCrop: false, pageIndex: 0);
        Assert.Contains("label은 인쇄된 문항 번호나 제목", automatic);
        Assert.DoesNotContain("목록에 없는 문항", automatic);

        // 교사가 끌어 지정한 박스는 거기 보이는 글자를 그대로 읽는다.
        Assert.DoesNotContain("목록에 없는 문항", OcrSchema.Instruction([new QuestionSpec("가설", null)], isCrop: true));
    }

    [Fact]
    public void Scope_keeps_only_the_teachers_questions()
    {
        QuestionSpec[] questions =
        [
            new("1. 가설", null, null, new QuestionArea(0, new NormalizedRect(0.1, 0.1, 0.8, 0.2))),
            new("소감", null),
            new("2쪽 문항", null, null, new QuestionArea(1, new NormalizedRect(0.1, 0.1, 0.8, 0.2))),
        ];

        Assert.True(QuestionScope.Includes(questions, 0, "1. 가설"));
        Assert.True(QuestionScope.Includes(questions, 1, "소감"));        // 자리를 정하지 않은 문항은 어느 쪽에서나
        Assert.False(QuestionScope.Includes(questions, 0, "2쪽 문항"));
        // 비슷한 이름은 다른 문항이다.
        foreach (var other in new[] { "2. 결과", "1 가설", "소감 (2)", "소감:" }) Assert.False(QuestionScope.Includes(questions, 0, other));
        // 문항을 정하지 않았으면 모두 쓴다.
        Assert.True(QuestionScope.Includes([], 0, "아무 문항"));
    }

    [Fact]
    public void Repeated_label_joins_into_the_chosen_question_but_a_printed_suffix_stays()
    {
        var parsed = OcrSchema.TryParse("""{"full_text":"","items":[{"label":" 소감","text":"하나","illegible":false},{"label":"소감","text":"둘","illegible":true},{"label":"가설 (2)","text":"셋","illegible":false}]}""")!;
        Assert.Equal([" 소감", "소감", "가설 (2)"], parsed.Items.Select(i => i.Label));   // 저장된 이름은 다시 읽어도 그대로다

        var joined = QuestionScope.JoinRepeats(parsed, [new QuestionSpec("소감", null), new QuestionSpec("가설", null)]);
        Assert.Equal([new OcrItem("소감", "하나\n둘", true), new OcrItem("가설 (2)", "셋", false)], joined.Items);

        // 붙인 (2)는 인쇄된 이름과 겹치지 않고, 정하지 않은 문항의 되풀이는 정한 문항에 섞이지 않는다.
        const string Printed = """{"full_text":"","items":[{"label":"Q","text":"1","illegible":false},{"label":"Q","text":"2","illegible":false},{"label":"Q (2)","text":"3","illegible":false}]}""";
        var q = OcrSchema.TryParse(Printed)!;
        Assert.Equal(["Q", "Q (3)", "Q (2)"], q.Items.Select(i => i.Label));
        Assert.Equal([("Q", "1\n2"), ("Q (2)", "3")], QuestionScope.JoinRepeats(q, [new QuestionSpec("Q", null), new QuestionSpec("Q (2)", null)]).Items.Select(i => (i.Label, i.Text)));
        var twice = OcrSchema.TryParse("""{"full_text":"","items":[{"label":"Q","text":"1","illegible":false},{"label":"Q","text":"2","illegible":false}]}""")!;
        // 원래 이름은 저장했다 읽어도 남아, 나중에 정한 "Q (2)"에 Q의 둘째 답이 섞이지 않는다.
        var back = OcrSchema.TryParse(OcrSchema.Serialize(QuestionScope.JoinRepeats(twice, [])))!;
        Assert.Equal([("Q", "Q"), ("Q (2)", "Q")], back.Items.Select(i => (i.Label, i.Source)));
        Assert.Equal(q.Items, OcrSchema.TryParse(OcrSchema.Serialize(q))!.Items);

        // 이름 없는 답에 붙인 이름은 정한 문항과 맞추지 않는다.
        var blank = OcrSchema.TryParse("""{"full_text":"","items":[{"label":"","text":"이름 없음","illegible":false},{"label":"문항 1","text":"맞는 답","illegible":false}]}""")!;
        var kept = QuestionScope.JoinRepeats(blank, [new QuestionSpec("문항 1", null)]);
        Assert.Equal("맞는 답", Assert.Single(kept.Items, i => i.Source == "문항 1").Text);
        Assert.Equal(2, kept.Items.Select(i => i.Label).Distinct().Count());
        var only = OcrSchema.TryParse("""{"full_text":"","items":[{"label":"","text":"이름 없음","illegible":false}]}""")!;
        Assert.Equal("문항 1 (다른 답)", QuestionScope.JoinRepeats(only, [new QuestionSpec("문항 1", null)]).Items.Single().Label);
        Assert.Equal(kept.Items, OcrSchema.TryParse(OcrSchema.Serialize(kept))!.Items);
        Assert.Equal(["Q", "Q (2)"], QuestionScope.JoinRepeats(twice, []).Items.Select(i => i.Label));
    }

    [Fact]
    public void Page_without_any_of_the_teachers_questions_asks_for_no_items()
    {
        QuestionSpec[] questions = [new("가설", null, null, new QuestionArea(1, new NormalizedRect(0.1, 0.5, 0.8, 0.3)))];

        var text = OcrSchema.Instruction(questions, isCrop: false, pageIndex: 0);

        Assert.DoesNotContain("가설", text);
        Assert.Contains("items는 빈 배열", text);
        Assert.DoesNotContain("items는 빈 배열", OcrSchema.Instruction([], isCrop: false, pageIndex: 0));
    }
}

public class EngineCatalogTests
{
    [Theory]
    [InlineData(EngineKind.Gemini)]
    [InlineData(EngineKind.Claude)]
    [InlineData(EngineKind.Codex)]
    public void Each_engine_has_models_with_valid_default_effort(EngineKind kind)
    {
        var models = EngineCatalog.Defaults(kind);
        Assert.NotEmpty(models);
        Assert.All(models, m => Assert.True(EngineCatalog.Accepts(m, m.DefaultEffort)));
    }

    [Fact]
    public void Unsupported_effort_is_rejected()
    {
        var haiku = EngineCatalog.Defaults(EngineKind.Claude).Single(m => m.Id == "haiku");
        Assert.False(EngineCatalog.Accepts(haiku, "high"));
        Assert.True(EngineCatalog.Accepts(haiku, null));
    }
}
