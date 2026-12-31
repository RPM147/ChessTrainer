using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Chess;
using System.Collections.Concurrent;
using OpenCvSharp;

namespace ChessTrainer.Core.Vision;

public sealed class Vision : IVisionAnalyzer
{
    public const double EmptyEdgeThreshold = 0.02;
    public const double PieceScoreThreshold = 0.40;

    public static readonly IReadOnlyDictionary<char, string> PIECES = new Dictionary<char, string>
    {
        ['P'] = "white_p",
        ['N'] = "white_n",
        ['B'] = "white_b",
        ['R'] = "white_r",
        ['Q'] = "white_q",
        ['K'] = "white_k",
        ['p'] = "black_p",
        ['n'] = "black_n",
        ['b'] = "black_b",
        ['r'] = "black_r",
        ['q'] = "black_q",
        ['k'] = "black_k",
    };

    private const double CenterCropRatio = 0.15;
    private const double CannyLowThreshold = 50;
    private const double CannyHighThreshold = 150;
    private const double TemplateSlackRatio = 0.03;
    // Measured on real piece sets, white and black bodies differ by at least 70.
    private const double MinColorContrast = 60;

    private readonly AppConfig _config;
    private readonly List<PieceTemplate> _templates;
    private readonly Dictionary<char, double> _bodyBrightness;
    private readonly ConcurrentDictionary<string, Lazy<Mat>> _resizedTemplateCache = new();
    private readonly object _frameLock = new();
    private Mat? _lastFrame;
    private char _lastSide;
    private BoardOrientation _lastOrientation;
    private VisionResult? _lastResult;
    private bool _disposed;

    public Vision(AppConfig config, string? templatesDir = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        _config = ConfigStore.Normalize(config);
        _templates = LoadTemplates(templatesDir ?? ConfigStore.TemplatesDir);
        _bodyBrightness = _templates
            .GroupBy(template => template.Piece)
            .ToDictionary(group => group.Key, group => group.Average(template => BodyBrightness(template.Gray)));
    }

    public int? LastClassifiedSquares { get; private set; }

    public VisionResult ImageToResult(Mat boardImage, char activeColor) =>
        ImageToResult(boardImage, activeColor, _config.BoardOrientation);

    public VisionResult ImageToResult(Mat boardImage, char activeColor, BoardOrientation orientation)
    {
        lock (_frameLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(boardImage);
            if (boardImage.Empty())
                throw new ArgumentException("Board image is empty.", nameof(boardImage));

            char side = NormalizeSide(activeColor);
            bool compatible = orientation == _lastOrientation && _lastFrame is not null
                && _lastFrame.Size() == boardImage.Size() && _lastFrame.Type() == boardImage.Type();
            if (compatible && Cv2.Norm(_lastFrame!, boardImage, NormTypes.INF) == 0)
            {
                LastClassifiedSquares = 0;
                if (_lastSide != side)
                {
                    _lastResult = _lastResult! with { Fen = SetActiveColor(_lastResult.Fen, side) };
                    _lastSide = side;
                }
                return _lastResult!;
            }

            // Relocation probes can span many board sizes over a long session.
            if (_lastFrame is not null && _lastFrame.Size() != boardImage.Size())
                ClearResizedTemplates();
            var result = ClassifyBoard(boardImage, side, orientation, compatible ? _lastFrame : null);
            var frame = boardImage.Clone();
            _lastFrame?.Dispose();
            _lastFrame = frame;
            _lastOrientation = orientation;
            _lastSide = side;
            _lastResult = result;
            return result;
        }
    }

    private VisionResult ClassifyBoard(Mat boardImage, char side, BoardOrientation orientation, Mat? previous)
    {
        var board = NewBoardArray();
        var orderedObservations = new SquareObservation[64];
        int classified = 0;

        Parallel.For(0, 64, index =>
        {
            int physicalRow = index / 8;
            int physicalCol = index % 8;
            var (row, col) = orientation == BoardOrientation.WhiteBottom
                ? (physicalRow, physicalCol) : (7 - physicalRow, 7 - physicalCol);
            int logical = row * 8 + col;
            var bounds = CellBounds(boardImage, physicalRow, physicalCol);
            if (previous is not null)
            {
                using var oldCell = new Mat(previous, bounds);
                using var newCell = new Mat(boardImage, bounds);
                if (Cv2.Norm(oldCell, newCell, NormTypes.INF) == 0)
                {
                    orderedObservations[logical] = _lastResult!.Squares[logical];
                    return;
                }
            }
            orderedObservations[logical] = ClassifyCell(boardImage, bounds, row, col);
            Interlocked.Increment(ref classified);
        });

        LastClassifiedSquares = classified;
        foreach (var observation in orderedObservations)
            board[observation.Row][observation.Col] = observation.Piece;

        string placement = BuildPlacement(board);
        string castling = DeriveCastling(placement);
        var occupiedScores = orderedObservations
            .Where(observation => observation.EdgeRatio >= EmptyEdgeThreshold)
            .Select(observation => observation.BestScore)
            .ToArray();
        double confidence = occupiedScores.Length == 0 ? 1.0 : occupiedScores.Average();
        string fen = GameLogic.BuildFen(placement, side, castling);

        return new VisionResult(fen, placement, confidence, board, orderedObservations);
    }

    public static bool ResultIsConfident(
        VisionResult result,
        double minConfidence,
        int maxLowConfidenceSquares)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Confidence >= minConfidence
            && result.LowConfidenceSquares.Count <= maxLowConfidenceSquares
            && ResultIsPlausible(result);
    }

    /// <summary>
    /// A frame without exactly one king per side, or with impossible material,
    /// cannot be a real chess position. Blank or mis-captured frames classify every square as empty
    /// with full confidence, so the gate must also check plausibility
    /// (FIX Phase 2.2).
    /// </summary>
    public static bool ResultIsPlausible(VisionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return PlacementIsPlausible(result.Placement);
    }

    internal static bool PlacementIsPlausible(string placement) =>
        placement.Count(piece => piece == 'K') == 1 && placement.Count(piece => piece == 'k') == 1
        && GameLogic.HasSupportedMaterial(placement);

    /// <summary>
    /// True when the board looks occupied but most pieces match no template:
    /// the site uses another piece set than the one that was calibrated.
    /// </summary>
    public static bool ResultSuggestsOtherPieceSet(VisionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        int occupied = result.Squares.Count(square => square.EdgeRatio >= EmptyEdgeThreshold);
        return occupied is >= 3 and <= 32 && result.LowConfidenceSquares.Count * 2 > occupied;
    }

    public const string OtherPieceSetMessage =
        "The pieces do not match. Check the profile or enter a new name and Auto Calibrate on a starting board.";

    public static string SetActiveColor(string fen, char side)
    {
        char normalized = NormalizeSide(side);
        ArgumentException.ThrowIfNullOrWhiteSpace(fen);

        var fields = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length < 2)
            throw new FormatException("FEN must contain at least placement and active-color fields.");

        fields[1] = normalized.ToString();
        return string.Join(' ', fields);
    }

    public void Dispose()
    {
        lock (_frameLock)
        {
            if (_disposed)
                return;

            _lastFrame?.Dispose();
            _lastFrame = null;
            _lastResult = null;

            foreach (var template in _templates)
                template.Gray.Dispose();
            ClearResizedTemplates();

            _disposed = true;
        }
    }

    private void ClearResizedTemplates()
    {
        foreach (var item in _resizedTemplateCache.Values)
            if (item.IsValueCreated)
                item.Value.Dispose();
        _resizedTemplateCache.Clear();
    }

    private SquareObservation ClassifyCell(Mat boardImage, Rect bounds, int standardRow, int standardCol)
    {
        using var cell = CropCell(boardImage, bounds);
        using var gray = ToGray(cell);
        using var edges = Canny(gray);

        double edgeRatio = EdgeRatio(edges);
        string square = SquareName(standardRow, standardCol);

        if (edgeRatio < EmptyEdgeThreshold)
        {
            return new SquareObservation(
                standardRow,
                standardCol,
                square,
                Piece: null,
                Confidence: 1.0,
                edgeRatio,
                BestScore: 0.0,
                BestMatch: null,
                LowConfidence: false);
        }

        var match = BestMatch(edges);
        if (match.Piece is { } shape)
            match = match with { Piece = ResolveColor(shape, BodyBrightness(gray)) };
        char? piece = match.Score > PieceScoreThreshold ? match.Piece : null;
        bool lowConfidence = piece is null;
        return new SquareObservation(
            standardRow,
            standardCol,
            square,
            piece,
            Confidence: match.Score,
            edgeRatio,
            BestScore: match.Score,
            BestMatch: match.Piece,
            lowConfidence);
    }

    private static List<PieceTemplate> LoadTemplates(string templatesDir)
    {
        if (string.IsNullOrWhiteSpace(templatesDir))
            throw new ArgumentException("Templates directory is required.", nameof(templatesDir));

        var templates = new List<PieceTemplate>(PIECES.Count);
        try
        {
            foreach (var piece in PIECES)
            {
                foreach (string path in FindTemplatePaths(templatesDir, piece.Value))
                {
                    using Mat? image = ImageIo.Read(path);
                    if (image is null)
                        throw new InvalidDataException($"Template image could not be decoded: {path}");

                    templates.Add(new PieceTemplate(piece.Key, Path.GetFileNameWithoutExtension(path), ToGray(image)));
                }
            }
        }
        catch
        {
            // FIX Phase 3.3: the constructor throws before Dispose can ever
            // run, so a partial load must release the Mats created so far.
            foreach (var template in templates)
                template.Gray.Dispose();
            throw;
        }

        return templates;
    }

    private static IReadOnlyList<string> FindTemplatePaths(string templatesDir, string templateName)
    {
        var paths = new List<string>();
        foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".bmp" })
        {
            string path = Path.Combine(templatesDir, templateName + extension);
            if (File.Exists(path))
                paths.Add(path);

            paths.AddRange(Directory
                .EnumerateFiles(templatesDir, templateName + "_*" + extension)
                .Order(StringComparer.OrdinalIgnoreCase));
        }

        if (paths.Count == 0)
            throw new FileNotFoundException($"Missing chess piece template '{templateName}' in '{templatesDir}'.");

        return paths;
    }

    private static Rect CellBounds(Mat boardImage, int row, int col)
    {
        int x0 = (int)Math.Round(col * boardImage.Width / 8.0);
        int x1 = (int)Math.Round((col + 1) * boardImage.Width / 8.0);
        int y0 = (int)Math.Round(row * boardImage.Height / 8.0);
        int y1 = (int)Math.Round((row + 1) * boardImage.Height / 8.0);

        return new Rect(x0, y0, Math.Max(1, x1 - x0), Math.Max(1, y1 - y0));
    }

    private static Mat CropCell(Mat boardImage, Rect bounds)
    {
        int width = bounds.Width;
        int height = bounds.Height;
        int marginX = Math.Min(width / 2 - 1, (int)Math.Round(width * CenterCropRatio));
        int marginY = Math.Min(height / 2 - 1, (int)Math.Round(height * CenterCropRatio));
        marginX = Math.Max(0, marginX);
        marginY = Math.Max(0, marginY);

        var rect = new Rect(bounds.X + marginX, bounds.Y + marginY, width - marginX * 2, height - marginY * 2);
        return new Mat(boardImage, rect);
    }

    private static Mat ToGray(Mat image)
    {
        if (image.Channels() == 1)
            return image.Clone();

        var gray = new Mat();
        var conversion = image.Channels() == 4
            ? ColorConversionCodes.BGRA2GRAY
            : ColorConversionCodes.BGR2GRAY;
        Cv2.CvtColor(image, gray, conversion);
        return gray;
    }

    private static Mat Canny(Mat gray)
    {
        var edges = new Mat();
        Cv2.Canny(gray, edges, CannyLowThreshold, CannyHighThreshold);
        return edges;
    }

    private static double EdgeRatio(Mat edges) =>
        Cv2.CountNonZero(edges) / (double)(edges.Rows * edges.Cols);

    /// <summary>
    /// Edges tell the shape but not reliably the color: in many piece sets the
    /// white and black outlines are identical. The body's brightness decides,
    /// compared with the calibrated white and black versions of the same shape.
    /// </summary>
    private char ResolveColor(char piece, double brightness)
    {
        double white = _bodyBrightness[char.ToUpperInvariant(piece)];
        double black = _bodyBrightness[char.ToLowerInvariant(piece)];
        if (Math.Abs(white - black) < MinColorContrast)
            return piece;

        return Math.Abs(brightness - white) < Math.Abs(brightness - black)
            ? char.ToUpperInvariant(piece)
            : char.ToLowerInvariant(piece);
    }

    // The lower middle of a cell is covered by the body of every piece.
    private static double BodyBrightness(Mat gray)
    {
        int left = gray.Width * 35 / 100;
        int top = gray.Height * 45 / 100;
        using var body = new Mat(gray, new Rect(
            left,
            top,
            Math.Max(1, gray.Width * 65 / 100 - left),
            Math.Max(1, gray.Height * 85 / 100 - top)));
        return Cv2.Mean(body).Val0;
    }

    private MatchResult BestMatch(Mat cellEdges)
    {
        MatchResult best = new(Piece: null, Score: double.NegativeInfinity);
        foreach (var template in _templates)
        {
            Mat resizedTemplate = GetResizedTemplate(template, cellEdges.Size());
            using var result = new Mat();
            Cv2.MatchTemplate(cellEdges, resizedTemplate, result, TemplateMatchModes.CCoeffNormed);
            Cv2.MinMaxLoc(result, out _, out double maxValue);
            if (double.IsNaN(maxValue))
                maxValue = double.NegativeInfinity;

            if (maxValue > best.Score)
                best = new MatchResult(template.Piece, maxValue);
        }

        return best.Score < 0
            ? best with { Score = 0.0 }
            : best;
    }

    /// <summary>
    /// Scales the picture first and finds its edges afterwards. Scaling a finished
    /// edge map breaks its one-pixel lines, so any board size other than the
    /// calibrated one used to fail.
    /// </summary>
    private static Mat PrepareTemplate(Mat gray, Size cellSize)
    {
        using var scaled = new Mat();
        if (gray.Size() == cellSize)
            gray.CopyTo(scaled);
        else
            Cv2.Resize(gray, scaled, cellSize, 0, 0,
                cellSize.Width < gray.Width ? InterpolationFlags.Area : InterpolationFlags.Cubic);

        using var edges = Canny(scaled);
        // A slightly smaller template can slide inside the cell, which absorbs
        // the rounding of square borders.
        int slackX = (int)Math.Round(cellSize.Width * TemplateSlackRatio);
        int slackY = (int)Math.Round(cellSize.Height * TemplateSlackRatio);
        using var inner = new Mat(edges, new Rect(
            slackX, slackY, cellSize.Width - slackX * 2, cellSize.Height - slackY * 2));
        return inner.Clone();
    }

    private Mat GetResizedTemplate(PieceTemplate template, Size targetSize)
    {
        string key = $"{template.CacheKey}:{targetSize.Width}x{targetSize.Height}";
        return _resizedTemplateCache.GetOrAdd(
            key,
            _ => new Lazy<Mat>(
                () => PrepareTemplate(template.Gray, targetSize),
                LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    private static string SquareName(int row, int col) =>
        $"{(char)('a' + col)}{8 - row}";

    private static char?[][] NewBoardArray()
    {
        var board = new char?[8][];
        for (int row = 0; row < board.Length; row++)
            board[row] = new char?[8];

        return board;
    }

    private static string BuildPlacement(char?[][] board)
    {
        var rows = new string[8];
        for (int row = 0; row < 8; row++)
        {
            var parts = new List<string>(8);
            int empty = 0;
            for (int col = 0; col < 8; col++)
            {
                char? piece = board[row][col];
                if (piece is null)
                {
                    empty++;
                    continue;
                }

                if (empty > 0)
                {
                    parts.Add(empty.ToString());
                    empty = 0;
                }

                parts.Add(piece.Value.ToString());
            }

            if (empty > 0)
                parts.Add(empty.ToString());

            rows[row] = string.Concat(parts);
        }

        return string.Join('/', rows);
    }

    // Per-frame positional derivation; GameState tracks the real, permanent
    // rights and only uses this as an initial seed (FIX Phase 2.1).
    private static string DeriveCastling(string placement) =>
        GameLogic.DerivePositionalCastling(placement);

    private static char NormalizeSide(char side) =>
        char.ToLowerInvariant(side) switch
        {
            'w' => 'w',
            'b' => 'b',
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Active color must be 'w' or 'b'."),
        };

    private sealed record PieceTemplate(char Piece, string Name, Mat Gray)
    {
        public string CacheKey { get; } = $"{Piece}:{Name}";
    }

    private sealed record MatchResult(char? Piece, double Score);
}
