using System.Collections.Immutable;
using ChessTrainer.Core.Analysis;

namespace ChessTrainer.Core.Chess;

public sealed record HistoryMove(PlayedMove Move, string San)
{
    public string Numbered => Move.FenBefore.Split(' ')[5] + (Move.Side == 'w' ? ". " : "... ") + San;
}

/// <summary>A single continuous main line. Position zero is the recorded starting position.</summary>
public sealed record GameRecord
{
    public const string StandardStart = GameLogic.StartPlacement + " w KQkq - 0 1";
    public string? FilePath { get; internal init; }
    public string StartFen { get; internal init; }
    public ImmutableList<HistoryMove> Moves { get; internal init; } = [];
    public ImmutableDictionary<string, string> Tags { get; internal init; } = ImmutableDictionary<string, string>.Empty;
    public string Result { get; internal init; } = "*";

    internal GameRecord(string startFen) => StartFen = startFen;

    public string FenAt(int ply) => ply == 0 ? StartFen : Moves[ply - 1].Move.FenAfter;

    internal static string BoardResult(string fen) => GameLogic.GetPositionStatus(fen) switch
    {
        PositionStatus.Checkmate => fen.Split(' ')[1] == "w" ? "0-1" : "1-0",
        PositionStatus.Stalemate => "1/2-1/2",
        _ => "*"
    };
}

/// <summary>Only the capture loop writes history. Published snapshots never change.</summary>
internal sealed class GameHistory(GameWriter? writer = null)
{
    private DateTime _started;
    public ImmutableList<GameRecord> Games { get; private set; } = [];

    public bool Observe(StateUpdate update, string fen)
    {
        if (update.Status is not (StateStatus.Changed or StateStatus.Initialized or StateStatus.Resync))
            return false;

        if (update.Status != StateStatus.Changed || Games.Count == 0)
            return Begin(fen);

        var game = Games[^1];
        var moves = game.Moves;
        if (update.TakenBack)
        {
            // GameState restores the originally selected side when the very
            // first move is undone, even if that move corrected the turn.
            if (moves.Count == 1 && game.StartFen.Split(' ')[0] == update.Placement)
            {
                game = game with { StartFen = fen };
                moves = moves.Clear();
            }
            else if (moves.Count == 0 || moves[^1].Move.FenBefore != fen)
                return Begin(fen);
            else
                moves = moves.RemoveAt(moves.Count - 1);
        }
        else
        {
            // An ambiguous intermediate promotion or incomplete reconstruction
            // must not create a fictitious move in the exported game.
            var added = update.Moves;
            if (added.Count != (update.TwoPlies ? 2 : 1) || added[^1].FenAfter != fen)
                return Begin(fen);

            string origin = added[0].FenBefore;
            if (moves.Count > 0 && moves[^1].Move.FenBefore == origin)
                moves = moves.RemoveAt(moves.Count - 1); // Corrected drag.
            if (moves.Count == 0)
                game = game with { StartFen = origin }; // First move can correct the selected turn.
            else if (moves[^1].Move.FenAfter != origin)
                return Begin(fen);

            foreach (var move in added)
            {
                if (move.FenBefore != (moves.Count == 0 ? game.StartFen : moves[^1].Move.FenAfter))
                    return Begin(fen);
                var (san, _) = AnalysisText.Variation(move.FenBefore, [move.Uci]);
                if (san == move.Uci || san.Length == 0)
                    return Begin(fen);
                moves = moves.Add(new HistoryMove(move, san));
            }
        }

        game = game with { Moves = moves, Result = GameRecord.BoardResult(fen) };
        Games = Games.SetItem(Games.Count - 1, writer?.Update(game, _started) ?? game);
        return true;
    }

    private bool Begin(string fen)
    {
        if (!GameLogic.IsValidPosition(fen))
            return false;
        _started = DateTime.Now;
        Games = Games.Add(new GameRecord(fen) { Result = GameRecord.BoardResult(fen) });
        return true;
    }
}
