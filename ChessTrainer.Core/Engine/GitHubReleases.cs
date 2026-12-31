using System.Text.Json;

namespace ChessTrainer.Core.Engine;

internal static class GitHubReleases
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    internal static HttpClient CreateClient(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ReleaseChecker/1.0");
        return client;
    }

    internal static async Task<T> LatestAsync<T>(HttpClient client, string repository, Func<JsonElement, T> parse,
        TimeSpan timeout, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        try
        {
            string url = $"https://api.github.com/repos/{repository}/releases/latest";
            string json = await client.GetStringAsync(url, deadline.Token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            return parse(document.RootElement);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("GitHub did not respond.");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("Invalid GitHub release data.", ex);
        }
    }
}

public sealed record AppRelease(Version Version, Uri Page)
{
    private const string Repository = "RPM147/ChessTrainer";
    private static readonly HttpClient Client = GitHubReleases.CreateClient(new HttpClientHandler());

    public static Task<AppRelease?> CheckAsync(Version current, CancellationToken token = default) =>
        CheckAsync(Client, current, token);

    internal static Task<AppRelease?> CheckAsync(HttpClient client, Version current, CancellationToken token = default) =>
        GitHubReleases.LatestAsync(client, Repository, root =>
        {
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            string? url = root.GetProperty("html_url").GetString();
            if (!tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version) ||
                version.Build < 0 || tag != $"v{version}" ||
                url != $"https://github.com/{Repository}/releases/tag/{tag}")
                throw new FormatException();
            return version > current ? new AppRelease(version, new Uri(url)) : null;
        }, GitHubReleases.Timeout, token);
}
