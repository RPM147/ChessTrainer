using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Engine;
using GeraChessBoard = global::Chess.ChessBoard;

namespace ChessTrainer.Core.Analysis;

public sealed record MoveReview(
    PlayedMove Move, string San, string Grade, string PlayedScore, string BestScore,
    double WinChanceBefore, double WinChanceAfter, string? BetterSan, string? BetterLine,
    string? Note, bool TakenBack = false)
{
    public int? MissedMateIn { get; private init; }
    public string? BetterUci { get; private init; }

    public static MoveReview? Create(PlayedMove move, IReadOnlyList<EngineLine> before,
        IReadOnlyList<EngineLine>? after = null)
    {
        if (before.FirstOrDefault() is not { } best || Chance(best) is not double bestChance)
            return null;

        if (!GeraChessBoard.TryLoadFromFen(move.FenBefore, out var root))
            return null;

        bool forced = root.Moves(allowAmbiguousCastle: false, generateSan: false).Count() == 1;
        bool terminal = IsTerminal(move, out bool checkmate);

        // Keep the score in its original perspective until formatting. In
        // particular, negating a mate-zero score would lose the winning side.
        var played = before.FirstOrDefault(line => line.Move == move.Uci);
        bool fromReply = played is null;
        if (terminal && !checkmate)
            played = new EngineLine(move.Uci, 0, null, 0, []);
        else if (played is null)
            played = checkmate ? new EngineLine("", null, 0, 0, []) : after?.FirstOrDefault();

        if (played is null || Chance(played) is not double chance)
            return null;

        char perspective = fromReply ? (move.Side == 'w' ? 'b' : 'w') : move.Side;
        double playedChance = checkmate ? 100 : fromReply ? 100 - chance : chance;
        bool bestMove = best.Move == move.Uci || checkmate;
        string grade = forced ? "Only move" : bestMove ? "Best" : GradeLoss(Math.Max(0, bestChance - playedChance));

        string? betterSan = null, betterLine = null, note = null;
        int? missedMate = null;
        if (!forced && !bestMove)
        {
            (betterSan, betterLine) = AnalysisText.Variation(move.FenBefore, best.Pv);
            if (best.MateIn is > 0 && !(played.MateIn.HasValue && playedChance == 100))
            {
                missedMate = best.MateIn;
                note = $"Missed mate in {missedMate}";
            }
            if (played.MateIn is int mate && playedChance == 0 && best.MateIn is not <= 0)
            {
                string allows = $"Allows mate in {Math.Abs((long)mate)}";
                note = note is null ? allows : $"{note}. {allows}";
            }
        }

        return new MoveReview(move, AnalysisText.Variation(move.FenBefore, [move.Uci]).Text, grade,
            AnalysisText.Evaluation(played, perspective).Score, AnalysisText.Evaluation(best, move.Side).Score,
            bestChance, playedChance, betterSan, betterLine, note)
        {
            MissedMateIn = missedMate,
            BetterUci = betterSan is null ? null : best.Move
        };
    }

    internal static bool IsTerminal(PlayedMove move, out bool checkmate)
    {
        var status = GameLogic.GetPositionStatus(move.FenAfter);
        checkmate = status == PositionStatus.Checkmate;
        return checkmate || status == PositionStatus.Stalemate;
    }

    internal static double? Chance(EngineLine line)
    {
        if (line.MateIn is int mate)
            return mate > 0 ? 100 : 0;
        if (line.ScoreCp is not int cp)
            return null;

        return 100 / (1 + Math.Exp(-0.00368208 * cp));
    }

    internal static string GradeLoss(double loss) => loss switch
    {
        < 2 => "Excellent",
        < 5 => "Good",
        < 10 => "Inaccuracy",
        < 15 => "Mistake",
        _ => "Blunder",
    };
}
