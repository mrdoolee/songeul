using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using Songeul.Infrastructure.Lookup;

namespace Songeul.Infrastructure.Tests.Lookup;

/// <summary>교사 토큰이 든 요청은 Apps Script 응답 주소로만, 본문 없이 리디렉트를 따라간다.</summary>
public sealed class GasClientTests
{
    private const string Url = "https://script.google.com/macros/s/AKfycbTESTDEPLOYMENT0123456789/exec";

    [Fact]
    public async Task Follows_the_google_response_redirect_with_a_bodyless_get()
    {
        var handler = new Redirecting("https://script.googleusercontent.com/macros/echo?user_content_key=abc");
        var result = await new GasClient(new HttpClient(handler)).PostAsync(Url, new JsonObject { ["token"] = "secret", ["action"] = "ping" }, CancellationToken.None);
        Assert.True(result.Ok, result.Error);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[1].Method);
        Assert.Null(handler.Requests[1].Body);
        Assert.Equal("script.googleusercontent.com", handler.Requests[1].Uri.Host);
    }

    [Theory]
    [InlineData("https://evil.example.com/collect")]
    [InlineData("http://script.googleusercontent.com/macros/echo")]
    [InlineData("https://script.googleusercontent.com.evil.example/x")]
    public async Task Does_not_follow_a_redirect_anywhere_else(string location)
    {
        var handler = new Redirecting(location);
        var result = await new GasClient(new HttpClient(handler)).PostAsync(Url, new JsonObject { ["token"] = "secret", ["action"] = "ping" }, CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Single(handler.Requests);
    }

    private sealed record Seen(HttpMethod Method, Uri Uri, string? Body);

    /// <summary>첫 POST에 302(Location)를, 그다음 요청에 성공 JSON을 돌려준다.</summary>
    private sealed class Redirecting(string location) : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new Seen(request.Method, request.RequestUri!, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            if (Requests.Count == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(location);
                return redirect;
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true,\"version\":3}", Encoding.UTF8, "application/json") };
        }
    }
}
