using System.Net;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class AppReleaseTests
{
    private const string Pages = "https://github.com/RPM147/ChessTrainer/releases/tag/";

    [Theory]
    [InlineData("v1.0.9", false)]
    [InlineData("v1.1.0", false)]
    [InlineData("v1.10.0", true)]
    public async Task Only_newer_releases_offer_a_page(string tag, bool newer)
    {
        var server = new Server(tag, Pages + tag);
        using var client = GitHubReleases.CreateClient(server);
        Assert.Equal(0, server.Requests);
        var update = await AppRelease.CheckAsync(client, new Version(1, 1, 0));
        Assert.Equal(1, server.Requests);
        Assert.Equal(newer ? Pages + tag : null, update?.Page.AbsoluteUri);
    }

    [Theory]
    [InlineData("latest", Pages + "latest")]
    [InlineData("v2.0.0", "http://github.com/RPM147/ChessTrainer/releases/tag/v2.0.0")]
    [InlineData("v2.0.0", "https://github.com/other/ChessTrainer/releases/tag/v2.0.0")]
    [InlineData("v2.0.0", Pages + "../../other")]
    public async Task Rejects_untrusted_or_malformed_release(string tag, string url)
    {
        using var client = GitHubReleases.CreateClient(new Server(tag, url));
        await Assert.ThrowsAsync<InvalidDataException>(() => AppRelease.CheckAsync(client, new Version(1, 1, 0)));
    }

    private sealed class Server(string tag, string url) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            Assert.Equal("https://api.github.com/repos/RPM147/ChessTrainer/releases/latest", request.RequestUri!.AbsoluteUri);
            Assert.NotEmpty(request.Headers.UserAgent);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"tag_name":"{{tag}}","html_url":"{{url}}"}""")
            });
        }
    }
}
