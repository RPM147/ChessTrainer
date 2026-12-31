namespace ChessTrainer.Core.Vision;

public sealed record SquareObservation(
    int Row,
    int Col,
    string Square,
    char? Piece,
    double Confidence,
    double EdgeRatio,
    double BestScore,
    char? BestMatch,
    bool LowConfidence);
