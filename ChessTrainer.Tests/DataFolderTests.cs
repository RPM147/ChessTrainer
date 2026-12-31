using System.Diagnostics;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public sealed class DataFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private string Source => Path.Combine(_root, "old");
    private string Target => Path.Combine(_root, "new");

    private static string Write(string folder, string name, string value = "data")
    {
        string file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, value);
        return file;
    }

    [Fact]
    public void Fresh_install_uses_isolated_data_and_does_not_replace_an_existing_folder()
    {
        Assert.Equal(Environment.GetEnvironmentVariable("CHESSTRAINER_DATA_DIR"), ConfigStore.DataDir);
        Assert.True(ConfigStore.TryMigrate(Source, Target));
        Assert.Empty(Directory.GetFileSystemEntries(Target));
        Write(Source, "config.json", "{}");
        Write(Target, "config.json", "current");
        Assert.True(ConfigStore.TryMigrate(Source, Target));
        Assert.Equal("current", File.ReadAllText(Path.Combine(Target, "config.json")));
    }

    [Fact]
    public void Failed_copy_leaves_no_target_and_retry_copies_only_legacy_data()
    {
        string[] names = ["templates/wP.png", "profiles/Other/templates/bP.png", "practice.json", "calibration-backup.zip"];
        foreach (string name in names)
            Write(Source, name);
        Write(Source, "config.json", "{}");
        Write(Source, "stockfish/engine.exe");
        Write(Source, "debug/log.txt");
        using (File.Open(Path.Combine(Source, names[1]), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.False(ConfigStore.TryMigrate(Source, Target));
        Assert.False(Directory.Exists(Target));
        Assert.Single(Directory.GetFileSystemEntries(_root));
        Assert.True(ConfigStore.TryMigrate(Source, Target));
        foreach (string name in names)
        {
            Assert.Equal("data", File.ReadAllText(Path.Combine(Target, name)));
            Assert.Equal("data", File.ReadAllText(Path.Combine(Source, name)));
        }
        Assert.Equal("{}", File.ReadAllText(Path.Combine(Source, "config.json")));
        Assert.False(Directory.Exists(Path.Combine(Target, "stockfish")));
        Assert.False(Directory.Exists(Path.Combine(Target, "debug")));
        var config = ConfigStore.Load(Path.Combine(Target, "config.json"));
        Assert.True(config.AutoSaveGames);
        Assert.False(config.SetupDismissed);
    }

    [Theory]
    [InlineData("templates/wP.png")]
    [InlineData("profiles/Other/templates/bP.bmp")]
    [InlineData("practice.json")]
    public void Import_refuses_existing_calibration_or_puzzles(string name)
    {
        string original = Write(Target, name);
        Write(Source, "config.json", "{}");
        Assert.Throws<InvalidOperationException>(() => ConfigStore.ImportFrom(Source, Target));
        Assert.Equal("data", File.ReadAllText(original));
        Assert.False(File.Exists(Path.Combine(Target, "config.json")));
    }

    [Fact]
    public void Import_validates_source_and_preserves_current_games_and_settings_backup()
    {
        string game = Write(Target, "games/keep.pgn");
        Write(Target, "config.json", "{}");
        Write(Source, "debug/test");
        Assert.Throws<InvalidDataException>(() => ConfigStore.ImportFrom(Source, Target));
        ConfigStore.Save(new AppConfig { EngineMoveTimeMs = 456 }, Path.Combine(Source, "config.json"));
        Write(Source, "templates/wP.jpg");
        Assert.Equal(456, ConfigStore.ImportFrom(Source, Target).EngineMoveTimeMs);
        Assert.True(ConfigStore.HasTemplates(Target));
        Assert.Equal("data", File.ReadAllText(game));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(Directory.GetDirectories(Target, "before-import-*").Single(), "config.json")));
    }

    [Fact]
    public void A_root_can_stage_an_import_but_has_no_parent_for_startup_migration()
    {
        string root = Path.GetPathRoot(_root)!;
        Assert.Equal(root, ConfigStore.StagingParent(root, merge: true));
        Assert.Throws<IOException>(() => ConfigStore.StagingParent(root, merge: false));
        Assert.Equal(_root, ConfigStore.StagingParent(Target, merge: false));
    }

    [Fact]
    public void Import_into_a_child_of_the_source_keeps_staging_out_of_the_result()
    {
        string child = Path.Combine(Source, "data");
        Directory.CreateDirectory(child);
        Write(Source, "config.json", "{}");
        Write(Source, "templates/wP.png");
        ConfigStore.ImportFrom(Source, child);
        Assert.True(ConfigStore.HasTemplates(child));
        Assert.Equal(["templates"], Directory.GetDirectories(child).Select(Path.GetFileName));
        Assert.Empty(Directory.GetDirectories(Source, ".import-*"));
    }

    [Fact]
    public void Import_into_a_copied_subtree_is_refused_without_leaving_staging()
    {
        string child = Path.Combine(Source, "templates", "data");
        string original = Write(child, "keep.txt");
        Write(Source, "config.json", "{}");
        Assert.Throws<IOException>(() => ConfigStore.ImportFrom(Source, child));
        Assert.Equal([original], Directory.GetFileSystemEntries(child));
        Assert.Empty(Directory.GetDirectories(Source, ".import-*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Failed_import_restores_replaced_settings_and_removes_new_entries()
    {
        string settings = Write(Target, "config.json", "original settings");
        string backup = Write(Target, "calibration-backup.zip", "original backup");
        Write(Source, "config.json", "{}");
        Write(Source, "practice.json");
        Write(Source, "calibration-backup.zip");
        using (File.Open(backup, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => ConfigStore.ImportFrom(Source, Target));
        Assert.Equal("original settings", File.ReadAllText(settings));
        Assert.Equal("original backup", File.ReadAllText(backup));
        Assert.False(File.Exists(Path.Combine(Target, "practice.json")));
        Assert.Empty(Directory.GetDirectories(Target));
        Assert.Empty(Directory.GetDirectories(_root, ".import-*"));
    }

    [Fact]
    public void Import_rejects_a_linked_source_folder_without_copying_its_contents()
    {
        string pieces = Path.Combine(_root, "pieces");
        string original = Write(pieces, "wP.png");
        string settings = Write(Target, "config.json", "original settings");
        Write(Source, "config.json", "{}");
        string link = Path.Combine(Source, "templates");
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                @"/d /c mklink /J templates ..\pieces")
            {
                WorkingDirectory = Source, UseShellExecute = false, CreateNoWindow = true
            })!;
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        else
            Directory.CreateSymbolicLink(link, pieces);

        try
        {
            Assert.True(File.Exists(Path.Combine(link, "wP.png")));
            Assert.Throws<IOException>(() => ConfigStore.ImportFrom(Source, Target));
        }
        finally { Directory.Delete(link); }
        Assert.Equal("original settings", File.ReadAllText(settings));
        Assert.Equal("data", File.ReadAllText(original));
        Assert.Empty(Directory.GetDirectories(Target));
        Assert.Empty(Directory.GetDirectories(_root, ".import-*"));
    }

    [Fact]
    public void Engine_search_prefers_filename_then_data_then_app_then_working_directory()
    {
        string[] roots = [Target, Source, _root];
        string[] candidates = ["stockfish/first.exe", "stockfish/second.exe"];
        Write(Target, candidates[1]);
        foreach (string root in roots.Reverse())
        {
            string file = Write(root, candidates[0]);
            Assert.Equal(Path.GetFullPath(file), StockfishEngine.FindEngine(candidates, roots));
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
