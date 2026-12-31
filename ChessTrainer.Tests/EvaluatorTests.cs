using ChessTrainer.Core.Calibration;
using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Debug;
using ChessTrainer.Core.Vision;
using OpenCvSharp;

namespace ChessTrainer.Tests;

public class EvaluatorTests
{
    private const int CellSize = 80;

    [Fact]
    public void Browser_captures_match_every_labeled_square_in_both_orientations()
    {
        var scores = VisionBenchmark.Evaluate(Path.Combine(AppContext.BaseDirectory, "Boards", "Chessground"));
        Assert.Equal(5, scores.Count);
        Assert.All(scores, score => Assert.True(score.Exact, $"{score.File}: {string.Join(", ", score.Errors)}"));
    }

    [Fact]
    public void Benchmark_counts_a_confident_wrong_piece_and_excludes_calibration_image()
    {
        string root = NewTempDir();
        try
        {
            string source = Path.Combine(AppContext.BaseDirectory, "Boards", "Chessground");
            foreach (string file in new[] { "start.png", "opening.png" })
                File.Copy(Path.Combine(source, file), Path.Combine(root, file));
            string labels = Path.Combine(root, "positions.tsv");
            string row = File.ReadLines(Path.Combine(source, "positions.tsv")).First();
            File.WriteAllText(labels, row.Replace("4P3", "4N3"));
            var score = Assert.Single(VisionBenchmark.Evaluate(root));
            Assert.True(score.Accepted);
            Assert.False(score.Exact);
            Assert.Equal("e4 N->P", Assert.Single(score.Errors));

            File.WriteAllText(labels, row.Replace("opening.png", "start.png"));
            Assert.Throws<InvalidDataException>(() => VisionBenchmark.Evaluate(root));
        }
        finally
        {
            DeleteDir(root);
        }
    }

    [Fact]
    public void Clean_synthetic_board_evaluates_as_pass()
    {
        using var board = CreateStartBoard(BoardOrientation.WhiteBottom);
        string tempRoot = NewTempDir();
        try
        {
            string templatesDir = Path.Combine(tempRoot, "templates");
            Calibration.ExtractTemplates(board, BoardOrientation.WhiteBottom, templatesDir);

            var evaluation = VisionEvaluator.EvaluateImage(
                board,
                templatesDir,
                BoardOrientation.WhiteBottom,
                minConfidence: 0.55,
                maxLowConfidenceSquares: 2);

            Assert.True(evaluation.PassesGate);
            Assert.Equal(GameLogic.StartPlacement, evaluation.Placement);
            Assert.Equal(0, evaluation.LowSquareCount);
            Assert.Empty(evaluation.LowConfidenceSquares);
        }
        finally
        {
            DeleteDir(tempRoot);
        }
    }

    [Fact]
    public void Saved_debug_sample_round_trips_through_directory_evaluator()
    {
        using var board = CreateStartBoard(BoardOrientation.WhiteBottom);
        string tempRoot = NewTempDir();
        try
        {
            string templatesDir = Path.Combine(tempRoot, "templates");
            string debugDir = Path.Combine(tempRoot, "debug");
            Calibration.ExtractTemplates(board, BoardOrientation.WhiteBottom, templatesDir);
            var config = new AppConfig
            {
                BoardOrientation = BoardOrientation.WhiteBottom,
                PlayerColor = PlayerColor.White,
                BoardRegion = new BoardRegion(12, 34, board.Width, board.Height),
                VisionMinConfidence = 0.55,
                VisionMaxLowConfidenceSquares = 2,
            };

            using var vision = new Vision(config, templatesDir);
            VisionResult result = vision.ImageToResult(board, activeColor: 'w');
            string samplePath = DebugSampleWriter.Save(
                board,
                result,
                config,
                "low-confidence",
                new DebugSampleMetadata(
                    ChangedSquares: ["e2", "e4"],
                    SideToMove: 'w',
                    StateStatus: "Changed",
                    Synced: true,
                    Reason: "test"),
                debugDir);

            var evaluations = VisionEvaluator.EvaluateDirectory(debugDir, templatesDir);

            var evaluation = Assert.Single(evaluations);
            Assert.Equal(samplePath, evaluation.SamplePath);
            Assert.True(evaluation.PassesGate);
            Assert.True(File.Exists(Path.Combine(samplePath, "board.png")));
            Assert.True(File.Exists(Path.Combine(samplePath, "report.json")));
        }
        finally
        {
            DeleteDir(tempRoot);
        }
    }

    [Fact]
    public void Debug_sample_quota_deletes_oldest_samples_beyond_cap()
    {
        string tempRoot = NewTempDir();
        try
        {
            string debugDir = Path.Combine(tempRoot, "debug");
            using var board = new Mat(8, 8, MatType.CV_8UC3, Scalar.All(40));
            var result = new VisionResult(
                GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq"),
                GameLogic.StartPlacement,
                Confidence: 1.0,
                BoardArray: [],
                Squares: []);
            var config = new AppConfig();

            string? newestSample = null;
            string unrelated = Directory.CreateDirectory(Path.Combine(debugDir, "personal")).FullName;
            string sentinel = Path.Combine(unrelated, "notes.txt");
            File.WriteAllText(sentinel, "keep");
            Directory.SetCreationTimeUtc(unrelated, DateTime.UtcNow.AddDays(-1));
            int total = DebugSampleWriter.MaxSampleDirectories + 5;
            for (int index = 0; index < total; index++)
                newestSample = DebugSampleWriter.Save(board, result, config, "desync", debugRoot: debugDir);

            Assert.Equal("keep", File.ReadAllText(sentinel));
            Assert.Equal(DebugSampleWriter.MaxSampleDirectories + 1, Directory.GetDirectories(debugDir).Length);
            Assert.True(Directory.Exists(newestSample));
        }
        finally
        {
            DeleteDir(tempRoot);
        }
    }

    [Fact]
    public void Sweep_rejects_a_blank_board_even_with_permissive_thresholds()
    {
        using var board = CreateStartBoard(BoardOrientation.WhiteBottom);
        using var blank = CreateEmptyBoard();
        string templates = NewTempDir();
        try
        {
            Calibration.ExtractTemplates(board, BoardOrientation.WhiteBottom, templates);
            var sample = VisionEvaluator.EvaluateImage(blank, templates, BoardOrientation.WhiteBottom, 0.55, 2);
            Assert.False(sample.PassesGate);
            Assert.Equal(1.0, sample.Confidence);
            Assert.All(VisionEvaluator.SweepThresholds([sample], [0.0, 0.55], [2, 64]),
                result => Assert.Equal(0, result.PassCount));
        }
        finally
        {
            DeleteDir(templates);
        }
    }

    [Fact]
    public void Sweep_thresholds_recomputes_pass_counts_without_rerunning_vision()
    {
        var evaluations = new[]
        {
            new SampleEvaluation(
                SamplePath: null,
                Confidence: 0.90,
                LowConfidenceSquares: [],
                LowSquareCount: 0,
                PassesGate: true,
                Placement: GameLogic.StartPlacement,
                Fen: GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq")),
            new SampleEvaluation(
                SamplePath: null,
                Confidence: 0.60,
                LowConfidenceSquares: ["a1", "b1", "c1"],
                LowSquareCount: 3,
                PassesGate: false,
                Placement: GameLogic.StartPlacement,
                Fen: GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq")),
        };

        var sweep = VisionEvaluator.SweepThresholds(
            evaluations,
            confidenceValues: [0.55, 0.95],
            maxLowValues: [2, 4]);

        Assert.Equal(4, sweep.Count);
        Assert.Equal(1, Find(sweep, 0.55, 2).PassCount);
        Assert.Equal(2, Find(sweep, 0.55, 4).PassCount);
        Assert.Equal(0, Find(sweep, 0.95, 4).PassCount);
    }

    private static ThresholdSweepResult Find(
        IReadOnlyList<ThresholdSweepResult> sweep,
        double minConfidence,
        int maxLow) =>
        sweep.Single(result =>
            Math.Abs(result.MinConfidence - minConfidence) < 0.0001
            && result.MaxLowConfidenceSquares == maxLow);

    private static Mat CreateStartBoard(BoardOrientation orientation)
    {
        var board = CreateEmptyBoard();
        var squares = GameLogic.PlacementToSquares(GameLogic.StartPlacement);
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                string square = $"{(char)('a' + col)}{8 - row}";
                char? piece = squares[square];
                if (piece is null)
                    continue;

                var (physicalRow, physicalCol) = orientation == BoardOrientation.WhiteBottom
                    ? (row, col)
                    : (7 - row, 7 - col);
                DrawPiece(board, CellRect(physicalRow, physicalCol), piece.Value);
            }
        }

        return board;
    }

    private static Mat CreateEmptyBoard()
    {
        var board = new Mat(CellSize * 8, CellSize * 8, MatType.CV_8UC3, Scalar.All(0));
        for (int row = 0; row < 8; row++)
        {
            for (int col = 0; col < 8; col++)
            {
                var shade = (row + col) % 2 == 0
                    ? new Scalar(230, 230, 230)
                    : new Scalar(180, 180, 180);
                Cv2.Rectangle(board, CellRect(row, col), shade, thickness: -1);
            }
        }

        return board;
    }

    private static void DrawPiece(Mat image, Rect rect, char piece)
    {
        string text = piece.ToString();
        var size = Cv2.GetTextSize(text, HersheyFonts.HersheySimplex, 1.25, 2, out _);
        var origin = new Point(
            rect.X + (rect.Width - size.Width) / 2,
            rect.Y + (rect.Height + size.Height) / 2);
        Cv2.PutText(
            image,
            text,
            origin,
            HersheyFonts.HersheySimplex,
            1.25,
            new Scalar(20, 20, 20),
            2,
            LineTypes.AntiAlias);
    }

    private static Rect CellRect(int row, int col) =>
        new(col * CellSize, row * CellSize, CellSize, CellSize);

    private static string NewTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ChessTrainer.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // best-effort
        }
    }
}
