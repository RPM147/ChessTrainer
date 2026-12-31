using System.Text.RegularExpressions;
using ChessTrainer.Core.Config;
using OpenCvSharp;

namespace ChessTrainer.Core.Vision;

public static class PieceProfiles
{
    public const string Default = "Default";

    public static string Validate(string name)
    {
        string value = name?.Trim() ?? "";
        if (!Regex.IsMatch(value, @"\A[\p{L}\p{Nd} _-]{1,40}\z")
            || Regex.IsMatch(value, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new ArgumentException("Use 1–40 letters, digits, spaces, underscores or hyphens for the profile.");
        return value.Equals(Default, StringComparison.OrdinalIgnoreCase) ? Default : value;
    }

    public static string Templates(string name, string? root = null)
    {
        name = Validate(name);
        root ??= ConfigStore.DataDir;
        string folder = root;
        if (name != Default)
        {
            string profiles = Path.Combine(root, "profiles");
            folder = Path.Combine(profiles, name);
            if (Linked(profiles) || Linked(folder))
                throw new IOException("Linked profile folders are not supported.");
        }
        string templates = Path.Combine(folder, "templates");
        if (Linked(templates))
            throw new IOException("Linked profile folders are not supported.");
        return templates;
    }

    public static IEnumerable<string> Names(string? root = null)
    {
        yield return Default;
        string profiles = Path.Combine(root ?? ConfigStore.DataDir, "profiles");
        if (!Directory.Exists(profiles) || Linked(profiles))
            yield break;

        foreach (string path in Directory.EnumerateDirectories(profiles).Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(path);
            string valid;
            try { valid = Validate(name); }
            catch (ArgumentException) { continue; }
            if (valid == name && valid != Default && !Linked(path) && Directory.Exists(Path.Combine(path, "templates")))
                yield return name;
        }
    }

    private static bool Linked(string directory) =>
        Directory.Exists(directory) && File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint);
}

/// <summary>Compare sets at startup and on a weak match. Stable frames only run the winning set.</summary>
internal sealed class ProfileVision : IVisionAnalyzer
{
    private readonly AppConfig _config;
    private readonly Dictionary<string, Vision> _sets = new(StringComparer.OrdinalIgnoreCase);
    private string _active;
    private VisionResult? _last;
    private VisionResult? _reported;

    public ProfileVision(AppConfig config, string? root = null)
    {
        _config = config;
        _active = PieceProfiles.Validate(config.PieceProfile);
        try
        {
            IEnumerable<string> names = [_active];
            if (config.AutoSelectProfile)
                names = names.Concat(PieceProfiles.Names(root));
            foreach (string name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    _sets.Add(name, new Vision(config, PieceProfiles.Templates(name, root)));
                }
                catch (Exception ex) when (config.AutoSelectProfile &&
                    ex is IOException or UnauthorizedAccessException or InvalidDataException or OpenCVException)
                {
                    // A missing or damaged alternate must not disable a working calibration.
                    System.Diagnostics.Trace.TraceWarning("Skipping profile {0}: {1}", name, ex.Message);
                }
            }
            if (_sets.Count == 0)
                throw new InvalidDataException("No usable piece profile. Calibrate on a starting position.");
            if (!_sets.ContainsKey(_active))
                _active = _sets.Keys.First();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int? LastClassifiedSquares { get; private set; }

    public VisionResult ImageToResult(Mat boardImage, char activeColor) =>
        ImageToResult(boardImage, activeColor, _config.BoardOrientation);

    public VisionResult ImageToResult(Mat boardImage, char activeColor, BoardOrientation orientation)
    {
        var best = _sets[_active].ImageToResult(boardImage, activeColor, orientation);
        LastClassifiedSquares = _sets[_active].LastClassifiedSquares;
        if (ReferenceEquals(best, _last))
            return _reported!;

        bool Passes(VisionResult result) => Vision.ResultIsConfident(result,
            _config.VisionMinConfidence, _config.VisionMaxLowConfidenceSquares);
        string winner = _active;
        if (_last is null || !Passes(best) || best.LowConfidenceSquares.Count != 0)
        {
            foreach (var (name, vision) in _sets)
            {
                if (name.Equals(_active, StringComparison.OrdinalIgnoreCase))
                    continue;
                var candidate = vision.ImageToResult(boardImage, activeColor, orientation);
                LastClassifiedSquares += vision.LastClassifiedSquares;
                if (!Passes(candidate))
                    continue;
                if (!Passes(best) || candidate.LowConfidenceSquares.Count < best.LowConfidenceSquares.Count
                    || (candidate.LowConfidenceSquares.Count == best.LowConfidenceSquares.Count
                        && candidate.Confidence > best.Confidence))
                {
                    winner = name;
                    best = candidate;
                }
            }
        }
        _active = winner;
        _last = best;
        return _reported = best with { ProfileName = winner };
    }

    public void Dispose()
    {
        foreach (var vision in _sets.Values)
            vision.Dispose();
        _sets.Clear();
    }
}
