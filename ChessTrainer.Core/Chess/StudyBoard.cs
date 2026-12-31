using Board = global::Chess.ChessBoard;

namespace ChessTrainer.Core.Chess;

/// <summary>An independent study line. Only a legal move or a successful load can replace history.</summary>
public sealed class StudyBoard
{
    private readonly List<(string Fen, string? Uci, string? San)> _history = [(GameRecord.StandardStart, null, null)];
    private int _index;

    public string Fen => _history[_index].Fen;
    public string Result => GameRecord.BoardResult(Fen);
    public string? LastMove => _history[_index].Uci;
    public string? LastSan => _history[_index].San;
    public bool CanUndo => _index > 0;
    public bool CanRedo => _index + 1 < _history.Count;

    public bool Load(string input)
    {
        string fen = input.Trim();
        if (fen.Equals("startpos", StringComparison.OrdinalIgnoreCase))
            fen = GameRecord.StandardStart;
        if (!GameLogic.ValidSetup(fen))
            return false;
        _history.Clear();
        _history.Add((fen, null, null));
        _index = 0;
        return true;
    }

    public string[] LegalMoves() => Board.LoadFromFen(Fen, global::Chess.AutoEndgameRules.None)
        .Moves(allowAmbiguousCastle: false, generateSan: false).Select(GameLogic.Uci).ToArray();

    public bool Play(string uci)
    {
        var board = Board.LoadFromFen(Fen, global::Chess.AutoEndgameRules.None);
        var move = board.Moves(allowAmbiguousCastle: false, generateSan: true)
            .FirstOrDefault(m => GameLogic.Uci(m) == uci);
        if (move is null || !board.Move(move))
            return false;
        var next = (board.ToFen(), uci, GameLogic.StandardSan(move.San));
        _history.RemoveRange(_index + 1, _history.Count - _index - 1);
        _history.Add(next);
        _index++;
        return true;
    }

    public void Undo() { if (CanUndo) _index--; }
    public void Redo() { if (CanRedo) _index++; }
}
