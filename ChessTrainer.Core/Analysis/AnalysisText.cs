using System.Globalization;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Engine;
using GeraChessBoard = global::Chess.ChessBoard;

namespace ChessTrainer.Core.Analysis;

public static class AnalysisText
{
    public static (string Score, string Verdict) Evaluation(EngineLine line, char sideToMove)
    {
        if (line.MateIn is int mate)
        {
            // Mate zero means the side to move is already mated.
            bool whiteWins = (mate > 0) == (sideToMove == 'w');
            string count = Math.Abs((long)mate).ToString(CultureInfo.InvariantCulture);
            return whiteWins ? ($"#{count}", $"White mates in {count}") : ($"#-{count}", $"Black mates in {count}");
        }

        if (line.ScoreCp is not int cp)
            return ("?", "Evaluation unavailable");

        long white = sideToMove == 'w' ? cp : -(long)cp;
        string score = (white / 100m).ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);
        string side = white > 0 ? "White" : "Black";
        string verdict = Math.Abs(white) switch
        {
            < 50 => "Equal",
            < 150 => $"{side} is slightly better",
            < 300 => $"{side} is better",
            _ => $"{side} is winning",
        };
        return (score, verdict);
    }

    internal static (bool Terminal, string Message) EmptyResult(PositionStatus status) =>
        status switch
        {
            PositionStatus.Checkmate => (true, "Checkmate"),
            PositionStatus.Stalemate => (true, "Stalemate"),
            PositionStatus.Invalid => (false, "Invalid position. Check Turn and board recognition."),
            _ => (false, "Analysis unavailable"),
        };

    public static string Study(PositionAnalysis analysis)
    {
        if (analysis.Lines.Count == 0)
            return EmptyResult(GameLogic.GetPositionStatus(analysis.Fen)).Message;

        return string.Join(Environment.NewLine, analysis.Lines.Select((line, index) =>
        {
            var (move, text) = Variation(analysis.Fen, line.Pv);
            string score = Evaluation(line, analysis.SideToMove).Score;
            return FormattableString.Invariant($"{index + 1}. {move}  {score}  {text}");
        }));
    }

    public static (string Move, string Text) Variation(string fen, IReadOnlyList<string> pv)
    {
        if (pv is null || pv.Count == 0)
            return ("", "");

        var plies = new List<string>();
        string? first = null;
        try
        {
            var board = GeraChessBoard.LoadFromFen(fen);
            string[] fields = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool white = fields[1] == "w";
            int number = int.Parse(fields[5], CultureInfo.InvariantCulture);
            foreach (string uci in pv.Take(8))
            {
                if (uci.Length is not (4 or 5))
                    break;

                string from = uci[..2];
                string to = uci[2..4];
                var move = board.Moves(allowAmbiguousCastle: false, generateSan: true)
                    .FirstOrDefault(m => m.OriginalPosition.ToString() == from
                        && m.NewPosition.ToString() == to
                        && (uci.Length == 4 ? !m.IsPromotion
                            : m.Promotion is { } piece && char.ToLowerInvariant(piece.ToFenChar()) == uci[4]));
                if (move is null || string.IsNullOrEmpty(move.San) || !board.Move(move))
                    break;

                string san = GameLogic.StandardSan(move.San);
                first ??= san;
                string prefix = white ? ". " : plies.Count == 0 ? "... " : "";
                plies.Add(prefix.Length == 0 ? san : number.ToString(CultureInfo.InvariantCulture) + prefix + san);
                if (!white)
                    number++;
                white = !white;
            }
        }
        catch
        {
            // A malformed FEN or a library failure must not discard already converted plies.
        }

        return first is null
            ? (pv.FirstOrDefault() ?? "", string.Join(" ", pv.Take(8)))
            : (first, string.Join(" ", plies));
    }
}
