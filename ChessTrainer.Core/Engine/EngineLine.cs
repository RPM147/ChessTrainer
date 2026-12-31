namespace ChessTrainer.Core.Engine;

/// <summary>UCI scores are relative to the side to move at the root.</summary>
public sealed record EngineLine(string Move, int? ScoreCp, int? MateIn, int Depth, IReadOnlyList<string> Pv);
