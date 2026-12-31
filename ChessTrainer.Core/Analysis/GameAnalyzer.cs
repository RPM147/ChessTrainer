using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Coaching;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Core.Analysis;

/// <summary>Point zero is the initial evaluation. Each subsequent point grades the move just played.</summary>
public sealed record PositionReview(int Ply, string Score, double? WhiteChance, MoveReview? Review)
{
    public bool IsError => Review?.Grade is "Inaccuracy" or "Mistake" or "Blunder";
    public bool MissedMate => Review?.MissedMateIn is not null;
    public MoveAdvice? Advice { get; init; }
    public IReadOnlyList<Tactic> PlayedTactics { get; init; } = [];
}

public static class GameAnalyzer
{
    /// <summary>Run on a worker with a dedicated engine. The caller owns and disposes the client.</summary>
    public static IReadOnlyList<PositionReview> Analyze(GameRecord game, IEngineClient engine,
        int moveTimeMs, CancellationToken token, IProgress<int>? progress = null)
    {
        var points = new List<PositionReview>(game.Moves.Count + 1);
        IReadOnlyList<EngineLine> before = [];
        for (int ply = 0; ply <= game.Moves.Count; ply++)
        {
            token.ThrowIfCancellationRequested();
            string fen = game.FenAt(ply);
            char side = fen.Split(' ')[1][0];
            var status = GameLogic.GetPositionStatus(fen);
            if (status == PositionStatus.Invalid)
                throw new InvalidDataException($"Invalid position at ply {ply}.");

            // The next root is also the reply evaluation for the preceding move.
            // A recorded resignation or agreed draw need not be a terminal board.
            var lines = status == PositionStatus.Playable
                ? engine.AnalyzeFullStrength(fen, moveTimeMs, 1, token) : [];
            token.ThrowIfCancellationRequested();
            var review = ply == 0 ? null : MoveReview.Create(game.Moves[ply - 1].Move, before, lines);
            var point = status switch
            {
                PositionStatus.Checkmate => new PositionReview(ply, "Mate", side == 'w' ? 0 : 100, review),
                PositionStatus.Stalemate => new PositionReview(ply, "Draw", 50, review),
                _ when lines.FirstOrDefault() is { } line && MoveReview.Chance(line) is double chance =>
                    new PositionReview(ply, AnalysisText.Evaluation(line, side).Score,
                        side == 'w' ? chance : 100 - chance, review),
                _ => new PositionReview(ply, "?", null, review)
            };
            points.Add(ply == 0 ? point : point with
            {
                PlayedTactics = Tactics.Find(fen.Split(' ')[0], game.Moves[ply - 1].Move.Uci[2..4]),
                Advice = review?.BetterUci is null ? null : MoveAdvice.Create(review, lines.FirstOrDefault())
            });
            before = lines;
            progress?.Report(ply + 1);
        }
        token.ThrowIfCancellationRequested();
        return points;
    }
}
