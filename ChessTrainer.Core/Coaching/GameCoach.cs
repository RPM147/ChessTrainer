using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Engine;
using Board = global::Chess.ChessBoard;

namespace ChessTrainer.Core.Coaching;

public enum GamePhase { Opening, Middlegame, Endgame }
public enum Answer { Illegal, Different, Correct, AlternateMate, Equivalent, Unchecked }

public sealed record MoveAdvice(string Topic, string Explanation, IReadOnlyList<Tactic> TacticsFound)
{
    internal static MoveAdvice? Create(MoveReview review, EngineLine? reply)
    {
        if (review.BetterUci is not { } uci || review.BetterSan is not { } san ||
            !Board.TryLoadFromFen(review.Move.FenBefore, out var board))
            return null;
        var move = board.Moves(allowAmbiguousCastle: false, generateSan: false)
            .FirstOrDefault(m => GameLogic.Uci(m) == uci);
        if (move is null || !board.Move(move))
            return null;

        string square = uci[2..4];
        var tactics = Tactics.Find(board.ToFen().Split(' ')[0], square);
        var facts = new List<string>();
        if (review.Note is { } note)
            facts.Add(note + ".");
        if (san.EndsWith('#'))
            facts.Add($"{san} ends the game immediately.");
        else
        {
            if (move.IsEnPassant)
                facts.Add($"{san} captures a pawn en passant.");
            else if (GameLogic.PlacementToSquares(review.Move.FenBefore.Split(' ')[0])[square] is char victim)
                facts.Add($"{san} captures the {Tactics.Name(victim)} on {square}.");
            if (move.Promotion is { } promotion)
                facts.Add($"{san} promotes the pawn to a {Tactics.Name(promotion.ToFenChar())}.");
            if (san.EndsWith('+'))
                facts.Add($"{san} gives check, so the opponent must answer the check.");
            foreach (var tactic in tactics)
                facts.Add(tactic.Description);
        }

        IReadOnlyList<Tactic> replyTactics = [];
        if (reply is not null && Board.TryLoadFromFen(review.Move.FenAfter, out var after))
        {
            var responseMove = after.Moves(allowAmbiguousCastle: false, generateSan: true)
                .FirstOrDefault(m => GameLogic.Uci(m) == reply.Move);
            if (responseMove is not null && after.Move(responseMove))
            {
                string response = GameLogic.StandardSan(responseMove.San);
                facts.Add($"After {review.San}, Stockfish suggests {response} for the opponent.");
                replyTactics = Tactics.Find(after.ToFen().Split(' ')[0], reply.Move[2..4]);
                foreach (var tactic in replyTactics)
                    facts.Add(tactic.Description);
            }
        }
        string mover = review.Move.Side == 'w' ? "White" : "Black";
        facts.Add(FormattableString.Invariant(
            $"Estimated chance for {mover} with {san} is {review.WinChanceBefore:0.0}% versus {review.WinChanceAfter:0.0}% after {review.San}."));
        var patterns = tactics.Concat(replyTactics).ToArray();
        string topic = review.MissedMateIn.HasValue || san.EndsWith('#') || reply?.MateIn is > 0 ? "Checkmate"
            : patterns.FirstOrDefault()?.Kind.ToString() ?? (san.Contains('x') ? "Capture" : "Position");
        return new MoveAdvice(topic, string.Join(" ", facts), patterns);
    }
}

public sealed record PracticePuzzle(string Fen, string Solution, string San, string Topic,
    string Explanation, string Line, double Loss)
{
    // Ignore the move number when revisiting an otherwise identical position.
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => Fen[..Fen.LastIndexOf(' ')] + "|" + Solution;

    public bool ForcesMate { get; init; }

    public Answer Check(string input) => Check(input, out _);

    internal Answer Check(string input, out PlayedMove? alternative)
    {
        alternative = null;
        string text = input.Trim().Replace('0', 'O');
        var board = Board.LoadFromFen(Fen);
        var move = board.Moves(allowAmbiguousCastle: false, generateSan: true)
            .FirstOrDefault(m => GameLogic.Uci(m).Equals(text, StringComparison.OrdinalIgnoreCase)
                || GameLogic.StandardSan(m.San) == text || GameLogic.StandardSan(m.San).TrimEnd('+', '#') == text);
        if (move is null)
            return Answer.Illegal;
        if (GameLogic.Uci(move) == Solution)
            return Answer.Correct;
        if (move.San?.EndsWith('#') == true)
            return Answer.AlternateMate;
        string uci = GameLogic.Uci(move);
        if (!board.Move(move))
            return Answer.Illegal;
        alternative = new PlayedMove(Fen, uci, board.ToFen(), Fen.Split(' ')[1][0]);
        return Answer.Different;
    }
}

public sealed record PhaseStats(GamePhase Phase, int Graded, int Errors, int MissedMates, double? MeanLoss);

public sealed record GameCoach(IReadOnlyList<PhaseStats> Stats, IReadOnlyList<PracticePuzzle> Puzzles)
{
    internal static GamePhase PhaseOf(string fen)
    {
        string[] fields = fen.Split(' ');
        int material = fields[0].Where(c => c is not ('K' or 'k' or 'P' or 'p')).Sum(Tactics.Value);
        if (material <= 26)
            return GamePhase.Endgame;
        return int.Parse(fields[5], System.Globalization.CultureInfo.InvariantCulture) <= 10
            ? GamePhase.Opening : GamePhase.Middlegame;
    }

    public static GameCoach ForPlayer(IReadOnlyList<PositionReview> report, char side)
    {
        if (side is not ('w' or 'b'))
            throw new ArgumentOutOfRangeException(nameof(side));

        var puzzles = new Dictionary<string, PracticePuzzle>();
        var graded = report.Where(p => p.Review is { TakenBack: false } r && r.Move.Side == side)
            .ToLookup(p => PhaseOf(p.Review!.Move.FenBefore));
        var stats = new List<PhaseStats>();
        foreach (var phase in Enum.GetValues<GamePhase>())
        {
            var positions = graded[phase];
            double total = 0;
            int count = 0;
            foreach (var point in positions)
            {
                var review = point.Review!;
                double loss = Math.Max(0, review.WinChanceBefore - review.WinChanceAfter);
                count++;
                total += loss;
                if (!(point.IsError || point.MissedMate) || point.Advice is not { } advice ||
                    review.BetterUci is null || review.BetterSan is null || review.BetterLine is null)
                    continue;

                var puzzle = new PracticePuzzle(review.Move.FenBefore, review.BetterUci, review.BetterSan,
                    advice.Topic, advice.Explanation, review.BetterLine, loss)
                {
                    ForcesMate = point.MissedMate
                };
                puzzles.TryAdd(puzzle.Key, puzzle);
            }
            stats.Add(new PhaseStats(phase, count, positions.Count(p => p.IsError), positions.Count(p => p.MissedMate),
                count == 0 ? null : total / count));
        }
        return new GameCoach(stats, puzzles.Values.ToArray());
    }
}
