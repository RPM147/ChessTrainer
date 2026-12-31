using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class StockfishUpdaterTests
{
    [Theory]
    [InlineData("Stockfish 19", "sf_20", true)]
    [InlineData("Stockfish 19", "sf_19.1", true)]
    [InlineData("Stockfish 9", "sf_19", true)]
    [InlineData("Stockfish 19", "sf_19", false)]
    [InlineData("Stockfish 19.1", "sf_19", false)]
    [InlineData("Stockfish dev-20261230-19005847", "sf_19", false)]
    [InlineData(null, "sf_19", true)]
    public async Task Offers_only_a_newer_stable_release(string? installed, string tag, bool offered)
    {
        using var folder = new EngineFolder();
        var check = await folder.Updater(new Server(tag), installed).CheckAsync();

        Assert.Equal(installed, check.Installed);
        Assert.Equal("Stockfish " + tag[3..], check.Latest);
        Assert.Equal(offered, check.Update is not null);
    }

    [Theory]
    [InlineData("stockfish-windows-x86-64-universal.zip", "other.zip")]
    [InlineData("https://github.com/official-stockfish/", "https://github.com/someone-else/")]
    [InlineData("sha256:", "md5:")]
    [InlineData("sf_20", "nightly")]
    [InlineData("{", "[")]
    public async Task Rejects_release_data_it_cannot_verify(string expected, string actual)
    {
        using var folder = new EngineFolder();
        var server = new Server("sf_20");
        server.Json = server.Json.Replace(expected, actual);

        await Assert.ThrowsAsync<InvalidDataException>(() => folder.Updater(server, "Stockfish 19").CheckAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Installs_a_verified_engine_and_cleans_up(bool hadEngine)
    {
        using var folder = new EngineFolder(hadEngine);
        Directory.CreateDirectory(Path.Combine(folder.Path, ".update-interrupted"));
        var updater = folder.Updater(new Server("sf_20"), hadEngine ? "Stockfish 19" : null);
        var progress = new List<double>();

        await updater.InstallAsync((await updater.CheckAsync()).Update!, new ProgressSink(progress.Add));

        Assert.Equal("Stockfish 20", folder.Engine);
        Assert.Single(Directory.EnumerateFileSystemEntries(folder.Path));
        Assert.Equal(1, progress[^1]);
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("stalled")]
    [InlineData("version")]
    [InlineData("broken")]
    [InlineData("cancelled")]
    [InlineData("missing")]
    public async Task A_failed_update_keeps_the_working_engine(string failure)
    {
        using var folder = new EngineFolder();
        using var cancel = new CancellationTokenSource();
        var server = new Server("sf_20", failure == "version" ? "Stockfish 18" : "Stockfish 20");
        var updater = folder.Updater(server, "Stockfish 19",
            failure == "broken" ? _ => throw new EngineUnresponsiveException("no reply") : null);
        var release = (await updater.CheckAsync()).Update!;
        switch (failure)
        {
            case "changed": server.Archive[^1] ^= 1; break;
            case "short": server.Archive = server.Archive[..^1]; break;
            case "long": server.Archive = [.. server.Archive, 0]; break;
            case "stalled": server.Stall = true; break;
            case "missing": server.Fail = true; break;
        }

        var report = failure == "cancelled" ? new ProgressSink(_ => cancel.Cancel()) : null;
        var error = await Record.ExceptionAsync(() => updater.InstallAsync(release, report, cancel.Token));

        Assert.IsAssignableFrom(failure switch
        {
            "stalled" => typeof(TimeoutException),
            "broken" => typeof(EngineUnresponsiveException),
            "cancelled" => typeof(OperationCanceledException),
            "missing" => typeof(HttpRequestException),
            _ => typeof(InvalidDataException)
        }, error);
        Assert.Equal("old engine", folder.Engine);
        Assert.Single(Directory.EnumerateFileSystemEntries(folder.Path));
    }

    [StockfishFact]
    public void The_installed_engine_reports_a_name_the_updater_can_compare()
    {
        using var engine = new StockfishEngine(options: new EngineOptions(Threads: 1, HashMb: 16));
        Assert.StartsWith("Stockfish ", engine.Name);
    }

    private sealed class ProgressSink(Action<double> action) : IProgress<double>
    {
        void IProgress<double>.Report(double value) => action(value);
    }

    // The fake engine is a text file holding the name it would report.
    internal sealed class EngineFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("ChessTrainer-Update-").FullName;
        public string Engine => File.ReadAllText(System.IO.Path.Combine(Path, StockfishUpdater.EngineFile));

        public EngineFolder(bool hadEngine = true)
        {
            if (hadEngine)
                File.WriteAllText(System.IO.Path.Combine(Path, StockfishUpdater.EngineFile), "old engine");
        }

        public StockfishUpdater Updater(Server server, string? installed, Func<string, string>? probe = null) =>
            new(server, Path, () => installed, probe ?? File.ReadAllText) { StallTimeout = TimeSpan.FromMilliseconds(300) };

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    internal sealed class Server : HttpMessageHandler
    {
        public byte[] Archive;
        public string Json;
        public bool Fail, Stall;
        public int Requests;

        public Server(string tag, string? engine = null)
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("stockfish/" + StockfishUpdater.EngineFile).Open());
                writer.Write(engine ?? "Stockfish " + tag[3..]);
            }
            Archive = stream.ToArray();
            string hash = Convert.ToHexString(SHA256.HashData(Archive)).ToLowerInvariant();
            Json = $$"""
                {"tag_name":"{{tag}}","assets":[{"name":"stockfish-windows-arm64-universal.zip"},
                {"name":"stockfish-windows-x86-64-universal.zip","size":{{Archive.Length}},"digest":"sha256:{{hash}}",
                "browser_download_url":"https://github.com/official-stockfish/Stockfish/releases/download/{{tag}}/stockfish-windows-x86-64-universal.zip"}]}
                """;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            await Task.Yield();
            if (Fail)
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (request.RequestUri!.Host == "api.github.com")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Json, Encoding.UTF8, "application/json") };
            if (Stall)
                await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Archive) };
        }
    }
}
