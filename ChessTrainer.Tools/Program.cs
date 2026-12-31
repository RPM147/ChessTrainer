using System.Globalization;
using ChessTrainer.Core.Debug;

const string EvaluateCommand = "evaluate-debug";

if (args.Length == 0 || IsHelp(args[0]))
{
    PrintHelp();
    return 0;
}

try
{
    return args[0] switch
    {
        EvaluateCommand => RunEvaluateDebug(args[1..]),
        "benchmark" => RunBenchmark(RequireOption(args[1..], "--boards")),
        _ => Fail($"Unknown command '{args[0]}'.")
    };
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static int RunBenchmark(string directory)
{
    var boards = VisionBenchmark.Evaluate(directory);
    foreach (var board in boards)
        Console.WriteLine($"{board.File} accepted={board.Accepted} errors={board.Errors.Count} {string.Join(", ", board.Errors)}");
    int exact = boards.Count(b => b.Exact);
    int squares = boards.Count * 64;
    int correct = squares - boards.Sum(b => b.Errors.Count);
    Console.WriteLine($"Accepted exact boards {exact}/{boards.Count}, correct squares {correct}/{squares}, " +
        $"wrong accepted {boards.Count(b => b.Accepted && !b.Exact)}, rejected {boards.Count(b => !b.Accepted)}");
    return exact == boards.Count ? 0 : 2;
}

static int RunEvaluateDebug(string[] args)
{
    if (args.Any(IsHelp))
    {
        PrintHelp();
        return 0;
    }

    string debugDir = RequireOption(args, "--debug");
    string templatesDir = RequireOption(args, "--templates");
    double[] confidenceValues = ReadDoubleList(args, "--confidence", [0.55]);
    int[] maxLowValues = ReadIntList(args, "--max-low", [2]);

    var evaluations = VisionEvaluator.EvaluateDirectory(debugDir, templatesDir);
    Console.WriteLine($"Samples: {evaluations.Count}");

    foreach (var evaluation in evaluations)
    {
        string sample = evaluation.SamplePath ?? "(image)";
        string status = evaluation.PassesGate ? "PASS" : "FAIL";
        Console.WriteLine(
            $"{status}  confidence={evaluation.Confidence:0.000}  low={evaluation.LowSquareCount}  {sample}");
        Console.WriteLine($"      fen={evaluation.Fen}");
    }

    Console.WriteLine();
    Console.WriteLine("Threshold sweep:");
    foreach (var result in VisionEvaluator.SweepThresholds(evaluations, confidenceValues, maxLowValues))
    {
        Console.WriteLine(
            $"minConf={result.MinConfidence:0.000} maxLow={result.MaxLowConfidenceSquares} " +
            $"pass={result.PassCount}/{result.TotalCount}");
    }

    return 0;
}

static string RequireOption(string[] args, string name)
{
    int index = Array.IndexOf(args, name);
    if (index < 0 || index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        throw new ArgumentException($"Missing required option {name}.");

    return args[index + 1];
}

static double[] ReadDoubleList(string[] args, string name, double[] defaults)
{
    string? raw = ReadOptional(args, name);
    if (raw is null)
        return defaults;

    return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(value => double.Parse(value, CultureInfo.InvariantCulture))
        .ToArray();
}

static int[] ReadIntList(string[] args, string name, int[] defaults)
{
    string? raw = ReadOptional(args, name);
    if (raw is null)
        return defaults;

    return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(value => int.Parse(value, CultureInfo.InvariantCulture))
        .ToArray();
}

static string? ReadOptional(string[] args, string name)
{
    int index = Array.IndexOf(args, name);
    if (index < 0)
        return null;
    if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
        throw new ArgumentException($"Missing value for option {name}.");

    return args[index + 1];
}

static bool IsHelp(string value) =>
    string.Equals(value, "-h", StringComparison.OrdinalIgnoreCase)
    || string.Equals(value, "--help", StringComparison.OrdinalIgnoreCase)
    || string.Equals(value, "help", StringComparison.OrdinalIgnoreCase);

static int Fail(string message)
{
    Console.Error.WriteLine(message);
    PrintHelp();
    return 1;
}

static void PrintHelp()
{
    Console.WriteLine(
        """
        ChessTrainer.Tools

        Commands:
          benchmark --boards <labeledBoardDir>
          evaluate-debug --debug <debugDir> --templates <templatesDir> [--confidence 0.55,0.65] [--max-low 2,4]

        Example:
          dotnet run --project .\ChessTrainer.Tools\ChessTrainer.Tools.csproj -- evaluate-debug --debug .\ChessTrainer.App\bin\Debug\net8.0-windows\debug --templates .\ChessTrainer.App\bin\Debug\net8.0-windows\templates --confidence 0.50,0.55,0.60 --max-low 1,2,4
        """);
}
