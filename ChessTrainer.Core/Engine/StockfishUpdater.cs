using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;

namespace ChessTrainer.Core.Engine;

public sealed record StockfishRelease(string Name, Version Version, Uri Download, long Size, string Sha256);

/// <summary>Installed is null without an engine. Update is null when there is nothing newer to install.</summary>
public sealed record StockfishUpdateCheck(string? Installed, string Latest, StockfishRelease? Update);

/// <summary>
/// Checks the official stable Stockfish release and installs it in the data folder.
/// Goes online only when called. The working engine is replaced after the
/// download matches the published checksum and the new engine plays a legal move.
/// </summary>
public sealed class StockfishUpdater
{
    public const string EngineFile = "stockfish-windows-x86-64-universal.exe";
    private const string AssetName = "stockfish-windows-x86-64-universal.zip";
    private const string Repository = "https://github.com/official-stockfish/Stockfish/";
    private const long MaxSize = 1L << 30;
    private readonly HttpClient _http;
    private readonly string _folder;
    private readonly Func<string?> _installedName;
    private readonly Func<string, string> _probe;

    public StockfishUpdater() : this(new HttpClientHandler(), Path.Combine(ConfigStore.DataDir, "stockfish"))
    {
    }

    internal StockfishUpdater(HttpMessageHandler handler, string folder,
        Func<string?>? installedName = null, Func<string, string>? probe = null)
    {
        _http = GitHubReleases.CreateClient(handler);
        _folder = folder;
        _installedName = installedName ?? InstalledName;
        _probe = probe ?? Probe;
    }

    /// <summary>A connection that delivers nothing for this long has failed.</summary>
    internal TimeSpan StallTimeout { get; init; } = GitHubReleases.Timeout;

    public Task<string?> InstalledAsync(CancellationToken token = default) => Task.Run(_installedName, token);

    public async Task<StockfishUpdateCheck> CheckAsync(CancellationToken token = default)
    {
        string? installed = await InstalledAsync(token).ConfigureAwait(false);
        var latest = await GitHubReleases.LatestAsync(_http, "official-stockfish/Stockfish", ParseRelease,
            StallTimeout, token).ConfigureAwait(false);
        // A development build has no comparable number. Never replace it with an older engine.
        bool newer = installed is null || ParseVersion(installed, "Stockfish ") is { } current && latest.Version > current;
        return new StockfishUpdateCheck(installed, latest.Name, newer ? latest : null);
    }

    /// <summary>Downloads, verifies and installs a release. Progress runs from 0 to 1 while downloading.</summary>
    public async Task InstallAsync(StockfishRelease release, IProgress<double>? progress = null,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        Directory.CreateDirectory(_folder);
        DeleteLeftovers();
        foreach (string unfinished in Directory.EnumerateDirectories(_folder, ".update-*"))
            DeleteFolder(unfinished);
        // Staging beside the engine keeps the final move on one drive.
        string staging = Path.Combine(_folder, $".update-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            string archive = Path.Combine(staging, "engine.zip");
            await DownloadAsync(release, archive, progress, token).ConfigureAwait(false);
            string engine = Path.Combine(staging, EngineFile);
            await Task.Run(() =>
            {
                Extract(archive, engine);
                token.ThrowIfCancellationRequested();
                if (ParseVersion(_probe(engine), "Stockfish ") != release.Version)
                    throw new InvalidDataException("The downloaded engine reports a different version.");
                token.ThrowIfCancellationRequested();
                Replace(engine);
            }, token).ConfigureAwait(false);
        }
        finally
        {
            DeleteFolder(staging);
        }
    }

    internal static Version? ParseVersion(string text, string prefix)
    {
        if (!text.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        string number = text[prefix.Length..];
        return Version.TryParse(number.Contains('.') ? number : number + ".0", out var version) ? version : null;
    }

    private static StockfishRelease ParseRelease(JsonElement root)
    {
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        var version = ParseVersion(tag, "sf_") ?? throw new FormatException("Unknown release tag.");
        var asset = root.GetProperty("assets").EnumerateArray()
            .Single(item => item.GetProperty("name").GetString() == AssetName);
        string digest = asset.GetProperty("digest").GetString() ?? "";
        string url = asset.GetProperty("browser_download_url").GetString() ?? "";
        long size = asset.GetProperty("size").GetInt64();
        if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71
            || !url.StartsWith(Repository + "releases/download/", StringComparison.Ordinal) || size is <= 0 or > MaxSize)
            throw new FormatException("Unexpected release data.");
        return new StockfishRelease($"Stockfish {tag[3..]}", version, new Uri(url), size, digest[7..]);
    }

    private async Task DownloadAsync(StockfishRelease release, string path, IProgress<double>? progress, CancellationToken token)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
        stall.CancelAfter(StallTimeout);
        try
        {
            using var response = await _http.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, stall.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var source = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            using var target = File.Create(path);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[1 << 17];
            long total = 0;
            int percent = -1;
            while (true)
            {
                stall.CancelAfter(StallTimeout);
                int read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                if (read == 0)
                    break;
                total += read;
                if (total > release.Size)
                    throw new InvalidDataException("The download does not match the published file.");
                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
                if ((int)(total * 100 / release.Size) is var now && now != percent)
                {
                    percent = now;
                    progress?.Report(now / 100.0);
                }
            }

            if (total != release.Size
                || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download does not match the published file.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The download stopped responding.");
        }
    }

    private static void Extract(string archive, string engine)
    {
        using var zip = ZipFile.OpenRead(archive);
        var entries = zip.Entries.Where(entry => entry.Name == EngineFile).ToArray();
        if (entries is not [{ Length: > 0 and <= MaxSize } entry])
            throw new InvalidDataException("The archive has no usable Windows engine.");
        entry.ExtractToFile(engine);
        File.SetLastWriteTimeUtc(engine, DateTime.UtcNow);
    }

    private void Replace(string engine)
    {
        string target = Path.Combine(_folder, EngineFile);
        string? replaced = null;
        if (File.Exists(target))
        {
            // Windows lets a running engine be renamed but not overwritten.
            replaced = Path.Combine(_folder, $"{EngineFile}.{Guid.NewGuid():N}.old");
            File.Move(target, replaced);
        }

        try
        {
            File.Move(engine, target);
        }
        catch when (replaced is not null)
        {
            File.Move(replaced, target);
            throw;
        }
        DeleteLeftovers();
    }

    // Closing the app can leave a partial download, and a replaced engine may
    // still be in use. The next update deletes both.
    private void DeleteLeftovers()
    {
        foreach (string file in Directory.EnumerateFiles(_folder, EngineFile + ".*.old"))
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void DeleteFolder(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string? InstalledName()
    {
        string path;
        try { path = StockfishEngine.ResolveStockfishPath(); }
        catch (FileNotFoundException) { return null; }
        using var engine = new StockfishEngine(path, new EngineOptions(Threads: 1, HashMb: 16));
        return engine.Name;
    }

    private static string Probe(string path)
    {
        using var engine = new StockfishEngine(path, new EngineOptions(Threads: 1, HashMb: 16));
        if (engine.GetBestMove(GameRecord.StandardStart, 50) is null)
            throw new InvalidDataException("The downloaded engine does not play.");
        return engine.Name;
    }
}
