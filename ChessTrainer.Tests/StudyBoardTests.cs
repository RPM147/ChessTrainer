using ChessTrainer.Core.Chess;

namespace ChessTrainer.Tests;

public class StudyBoardTests
{
    [Fact]
    public void Moves_undo_redo_and_branching_keep_the_complete_position()
    {
        var board = new StudyBoard();
        Assert.Equal(20, board.LegalMoves().Length);
        Assert.True(board.Play("e2e4"));
        Assert.Equal("e4", board.LastSan);
        Assert.EndsWith(" b KQkq e3 0 1", board.Fen);
        string first = board.Fen;
        Assert.True(board.Play("g8f6"));
        string second = board.Fen;
        board.Undo();
        Assert.Equal(first, board.Fen);
        Assert.False(board.Play("e4e5"));
        Assert.False(board.Load("illegal"));
        Assert.False(board.Load("4k3/8/8/8/8/8/8/4K3 w KQkq - 0 1"));
        Assert.True(board.CanRedo);
        board.Redo();
        Assert.Equal(second, board.Fen);
        board.Undo();
        Assert.True(board.Play("e7e5"));
        Assert.False(board.CanRedo);
        Assert.True(board.Load("startpos"));
        Assert.False(board.CanUndo);
        Assert.Null(board.LastMove);
    }

    [Theory]
    [InlineData("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1", "e1g1", "O-O", "R4RK1 b kq - 1 1")]
    [InlineData("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 7", "e5d6", "exd6", "/3P4/8/")]
    [InlineData("7k/8/8/8/8/8/5pp1/K7 b - - 0 37", "g2g1n", "g1=N", "K5n1 w - - 0 38")]
    public void Special_moves_round_trip(string fen, string move, string san, string fragment)
    {
        var board = new StudyBoard();
        Assert.True(board.Load(fen));
        Assert.Contains(move, board.LegalMoves());
        Assert.True(board.Play(move));
        Assert.Equal(san, board.LastSan);
        Assert.Contains(fragment, board.Fen);
        board.Undo();
        Assert.Equal(fen, board.Fen);
    }

    [Fact]
    public void Mate_ends_the_line_but_can_be_undone()
    {
        var board = new StudyBoard();
        Assert.True(board.Load("7k/8/5KQ1/8/8/8/8/8 w - - 0 1"));
        Assert.True(board.Play("g6g7"));
        Assert.Equal("1-0", board.Result);
        Assert.Empty(board.LegalMoves());
        Assert.False(board.Play("h8h7"));
        board.Undo();
        Assert.Equal("*", board.Result);
        Assert.Contains("g6g7", board.LegalMoves());
    }
}
