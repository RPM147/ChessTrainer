namespace ChessTrainer.Core.Vision;

public sealed record VisionResult(
    string Fen,
    string Placement,
    double Confidence,
    char?[][] BoardArray,
    IReadOnlyList<SquareObservation> Squares)
{
    public string? ProfileName { get; init; }

    public IReadOnlyList<string> LowConfidenceSquares =>
        Squares.Where(square => square.LowConfidence).Select(square => square.Square).ToArray();
}
