using ChessTrainer.Core.Vision;

namespace ChessTrainer.Core.Config;

public static partial class ConfigStore
{
    private static readonly string[] LegacyFiles = ["config.json", "practice.json", "calibration-backup.zip"];
    private static readonly string[] LegacyFolders = ["templates", "profiles"];

    public static string DataDir { get; private set; } = DefaultDirectory();

    private static string DefaultDirectory()
    {
        string? path = Environment.GetEnvironmentVariable("CHESSTRAINER_DATA_DIR");
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChessTrainer");
    }

    public static bool InitializeData()
    {
        string target = DefaultDirectory();
        bool success = TryMigrate(AppDir, target);
        DataDir = success ? target : AppDir;
        return success;
    }

    internal static bool TryMigrate(string source, string target)
    {
        if (Directory.Exists(target))
            return true;
        try
        {
            if (LegacyEntries(source).Any())
                CopyLegacy(source, target);
            else
                Directory.CreateDirectory(target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool HasTemplates(string? root = null) => PieceProfiles.Names(root).Any(name =>
    {
        string folder = PieceProfiles.Templates(name, root);
        return Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any(file =>
            Path.GetExtension(file).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp");
    });

    private static IEnumerable<string> LegacyEntries(string folder) =>
        LegacyFiles.Where(name => File.Exists(Path.Combine(folder, name)))
            .Concat(LegacyFolders.Where(name => Directory.Exists(Path.Combine(folder, name))));

    public static AppConfig ImportFrom(string folder) => ImportFrom(folder, DataDir);

    internal static AppConfig ImportFrom(string folder, string target)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        if (folder.Equals(target, StringComparison.OrdinalIgnoreCase) || !LegacyEntries(folder).Any())
            throw new InvalidDataException("No ChessTrainer 1.0 data in this folder.");
        if (HasTemplates(target) || File.Exists(Path.Combine(target, "practice.json")))
            throw new InvalidOperationException("The data folder already contains templates or saved practice.");
        CopyLegacy(folder, target, import: true);
        return Load(Path.Combine(target, "config.json"));
    }

    internal static string StagingParent(string target, bool merge) =>
        merge ? target : Path.GetDirectoryName(target) ?? throw new IOException("The data folder has no parent.");

    private static void CopyLegacy(string source, string target, bool import = false)
    {
        bool merge = import && Directory.Exists(target);
        string stage = Path.Combine(StagingParent(target, merge), $".import-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(stage);
            foreach (string name in LegacyEntries(source))
                CopyEntry(Path.Combine(source, name), Path.Combine(stage, name), stage);
            if (merge)
                MergeImport(stage, target);
            else
                Directory.Move(stage, target);
        }
        finally
        {
            try { Directory.Delete(stage, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void CopyEntry(string source, string destination, string stage)
    {
        var attributes = File.GetAttributes(source);
        if (attributes.HasFlag(FileAttributes.ReparsePoint) ||
            Path.GetFullPath(source).Equals(stage, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Cannot import linked or nested data.");
        if (!attributes.HasFlag(FileAttributes.Directory))
        {
            File.Copy(source, destination);
            File.SetAttributes(destination, FileAttributes.Normal);
            return;
        }
        Directory.CreateDirectory(destination);
        foreach (string entry in Directory.EnumerateFileSystemEntries(source))
            CopyEntry(entry, Path.Combine(destination, Path.GetFileName(entry)), stage);
    }

    // Keep replaced settings and backups. Games, engines and unrelated files stay in place.
    private static void MergeImport(string stage, string target)
    {
        string backup = Path.Combine(target, $"before-import-{Guid.NewGuid():N}");
        var undo = new Stack<Action>();
        try
        {
            foreach (string name in LegacyEntries(stage))
            {
                string entry = Path.Combine(stage, name);
                string destination = Path.Combine(target, name);
                if (File.Exists(destination) || Directory.Exists(destination))
                {
                    Directory.CreateDirectory(backup);
                    string previous = Path.Combine(backup, name);
                    Move(destination, previous);
                    undo.Push(() => Move(previous, destination));
                }
                Move(entry, destination);
                undo.Push(() => Move(destination, entry));
            }
        }
        catch
        {
            while (undo.TryPop(out var restore))
                restore();
            if (Directory.Exists(backup))
                Directory.Delete(backup);
            throw;
        }

        static void Move(string from, string to)
        {
            if (Directory.Exists(from))
                Directory.Move(from, to);
            else
                File.Move(from, to);
        }
    }
}
