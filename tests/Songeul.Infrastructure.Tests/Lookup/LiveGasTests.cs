using System.Net.Http;
using System.Text.Json.Nodes;
using Songeul.Infrastructure.Lookup;
using Songeul.Infrastructure.Storage;

namespace Songeul.Infrastructure.Tests.Lookup;

/// <summary>
/// 실제로 배포한 학생 조회 웹 앱을 앱과 같은 GasClient로 부른다. SONGEUL_GAS_URL과 SONGEUL_GAS_TOKEN이 있을 때만
/// 실행한다(scripts\deploy-gas.ps1로 만든 시험 배포). 평소에는 아무것도 하지 않는다. 가상 학생 ID만 쓴다.
/// </summary>
public sealed class LiveGasTests
{
    private static readonly string? Url = Environment.GetEnvironmentVariable("SONGEUL_GAS_URL");
    private static readonly string? Token = Environment.GetEnvironmentVariable("SONGEUL_GAS_TOKEN");

    [Fact]
    public async Task Deployed_script_answers_like_the_app_expects()
    {
        if (Url is not string url || Token is null) return;
        using var http = GasClient.CreateHttpClient();   // 앱과 같이 리디렉트를 직접 따라간다
        var gas = new GasClient(http);
        Task<GasResult> Post(JsonObject body) => gas.PostAsync(url, body, CancellationToken.None);

        var service = new StudentLookupService(null!, gas, null!, null!, null!);
        Assert.Null(await service.VerifyAsync(url, Token, CancellationToken.None));
        Assert.Equal(StudentLookupService.NotThisCode, await service.VerifyAsync(url, GasScript.NewToken(), CancellationToken.None));

        var ping = await Post(new JsonObject { ["token"] = Token, ["action"] = "ping" });
        Assert.True(ping.Ok, ping.Error);
        Assert.Equal(GasScript.Version, ping.Body!["version"]!.GetValue<int>());

        var wrong = await Post(new JsonObject { ["token"] = "wrong-token", ["action"] = "ping" });
        Assert.False(wrong.Ok);
        Assert.Contains("코드 복사", wrong.Error);

        var code = LookupRepository.NewCode();
        var publicId = "live" + Guid.NewGuid().ToString("N")[..10];
        var assignmentId = "liveasg" + Guid.NewGuid().ToString("N")[..8];
        var set = await Post(new JsonObject
        {
            ["token"] = Token, ["action"] = "setCode", ["term"] = "2099-1", ["publicId"] = publicId, ["codeHash"] = LookupRepository.LinkHash(code, "2201"),
        });
        Assert.True(set.Ok, set.Error);
        var push = await Post(new JsonObject
        {
            ["token"] = Token, ["action"] = "pushStatus", ["term"] = "2099-1",
            ["assignment"] = new JsonObject { ["id"] = assignmentId, ["name"] = "시험 과제", ["assignedOn"] = "2099-03-02" },
            ["rows"] = new JsonArray(new JsonObject
            {
                ["publicId"] = publicId, ["status"] = "제출", ["updatedAt"] = "2099-03-02T09:00",
                ["answers"] = new JsonArray(new JsonObject { ["q"] = "결론", ["a"] = "시험 답" }),
            }),
        });
        Assert.True(push.Ok, push.Error);
        var layout = await Post(new JsonObject
        {
            ["token"] = Token, ["action"] = "setLayout", ["term"] = "2099-1",
            ["items"] = new JsonArray(new JsonObject { ["assignmentId"] = assignmentId, ["position"] = 0, ["visible"] = true }),
        });
        Assert.True(layout.Ok, layout.Error);

        // 링크 화면은 학번만 묻고 과제·답은 싣지 않는다(학번 확인 뒤 google.script.run으로 받는다).
        var page = await http.GetStringAsync(StudentLookupService.Link(url, code));
        Assert.Contains("학번", page);
        Assert.DoesNotContain("시험 과제", page);
        Assert.DoesNotContain("시험 답", page);

        var revoke = await Post(new JsonObject { ["token"] = Token, ["action"] = "revoke", ["term"] = "2099-1", ["publicId"] = publicId });
        Assert.True(revoke.Ok, revoke.Error);
        var cleared = await Post(new JsonObject { ["token"] = Token, ["action"] = "removeAssignment", ["term"] = "2099-1", ["assignmentId"] = assignmentId });
        Assert.True(cleared.Ok, cleared.Error);
        var cleared2 = await Post(new JsonObject { ["token"] = Token, ["action"] = "setLayout", ["term"] = "2099-1", ["items"] = new JsonArray() });
        Assert.True(cleared2.Ok, cleared2.Error);
    }
}
