using System.Text.RegularExpressions;
using Songeul.Infrastructure.Lookup;

namespace Songeul.Infrastructure.Tests.Lookup;

public sealed class GasScriptTests
{
    private const string Token = "tok-abcdefghijklmnopqrstuvwxyz012345";

    [Fact]
    public void Build_fills_token_into_one_paste_ready_file()
    {
        var code = GasScript.Build(Token);
        Assert.Contains("function doPost", code);
        Assert.Contains("function doGet", code);
        Assert.Contains("function handlePost_", code);
        Assert.Single(Regex.Matches(code, Regex.Escape(Token)));
        Assert.DoesNotContain(GasScript.Placeholder, code);
    }

    [Fact]
    public void Version_matches_embedded_logic()
    {
        var match = Regex.Match(GasScript.Build(Token), @"var LOGIC_VERSION = (\d+);");
        Assert.True(match.Success);
        Assert.Equal(GasScript.Version, int.Parse(match.Groups[1].Value));
    }

    [Fact]
    public void New_tokens_are_random_url_safe()
    {
        var a = GasScript.NewToken();
        var b = GasScript.NewToken();
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a);
        Assert.NotEqual(a, b);
        GasScript.Build(a);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("has space in the token value abcdefghijklmn")]
    [InlineData("quote'breaks-the-script-abcdefghijklmnopqrst")]
    public void Bad_tokens_are_rejected(string token) => Assert.Throws<ArgumentException>(() => GasScript.Build(token));
}
