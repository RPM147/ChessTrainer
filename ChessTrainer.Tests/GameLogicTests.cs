using ChessTrainer.Core.Chess;

namespace ChessTrainer.Tests;

public class GameLogicTests
{
    [Theory]
    [InlineData("P3k3/8/8/8/8/8/8/4K3 w - - 0 1")]
    [InlineData("4k3/8/8/8/8/8/8/p3K3 b - - 0 1")]
    [InlineData("4k3/8/8/8/8/P7/PPPPPPPP/4K3 w - - 0 1")]
    [InlineData("4k3/pppppppp/p7/8/8/8/8/4K3 b - - 0 1")]
    [InlineData("4k3/8/8/8/8/N7/PPPPPPPP/RNBQKBNR w - - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/n7/8/8/8/8/4K3 b - - 0 1")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNQQKBNR w KQkq - 0 1")]
    [InlineData("7k/5ppp/8/8/8/8/PPPPPPP1/QQRRRK2 w - - 0 1")]
    [InlineData("4k3/8/8/8/8/qqqqqqqq/qq6/7K b - - 0 1")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - e3 0 1")]
    [InlineData("4k3/8/8/8/8/8/8/4K3 b - e6 0 1")]
    [InlineData(GameLogic.StartPlacement + " w KQkq - 1001 1")]
    [InlineData(GameLogic.StartPlacement + " w KQkq - 0 10001")]
    [InlineData(GameLogic.StartPlacement + " w KQkq - 100000 1")]
    [InlineData(GameLogic.StartPlacement + " w KQkq - 0 999999")]
    public void Unsupported_positions_are_invalid_for_both_search_and_setup(string fen)
    {
        Assert.Equal(PositionStatus.Invalid, GameLogic.GetPositionStatus(fen));
        Assert.False(GameLogic.ValidSetup(fen));
    }

    [Theory]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPP1/RNQQKBNR w Qkq - 0 1")]
    [InlineData("7k/5ppp/8/8/8/NNN5/PPPPPPP1/4K3 w - - 0 1")]
    [InlineData("7k/5ppp/8/8/8/QQQQQQQQ/Q7/4K3 w - - 0 1")]
    public void Promoted_pieces_are_valid_while_pawns_can_account_for_them(string fen) =>
        Assert.True(GameLogic.ValidSetup(fen));

    [Fact]
    public void Setup_clocks_leave_room_for_play_below_the_engine_limit()
    {
        const string start = GameLogic.StartPlacement + " w KQkq - ";
        Assert.True(GameLogic.ValidSetup(start + "500 5000"));
        Assert.False(GameLogic.ValidSetup(start + "501 1"));
        Assert.False(GameLogic.ValidSetup(start + "0 5001"));
        Assert.Equal(PositionStatus.Playable, GameLogic.GetPositionStatus(start + "1000 10000"));

        var board = new StudyBoard();
        Assert.True(board.Load("7k/8/5KQ1/8/8/8/8/8 w - - 500 5000"));
        Assert.True(board.Play("g6g7"));
        Assert.Equal("1-0", board.Result);
    }

    [Fact]
    public void InferSideToMove_returns_black_after_white_move()
    {
        const string afterE4 = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR";

        char? side = GameLogic.InferSideToMove(GameLogic.StartPlacement, afterE4);

        Assert.Equal('b', side);
    }

    [Fact]
    public void InferSideToMove_returns_white_after_black_move()
    {
        const string afterE4 = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR";
        const string afterE4E5 = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR";

        char? side = GameLogic.InferSideToMove(afterE4, afterE4E5);

        Assert.Equal('w', side);
    }

    [Fact]
    public void InferSideToMove_returns_null_for_impossible_change()
    {
        const string impossible = "8/8/8/8/8/8/8/8";

        char? side = GameLogic.InferSideToMove(GameLogic.StartPlacement, impossible);

        Assert.Null(side);
    }

    [Fact]
    public void InferSideToMove_detects_white_kingside_castling()
    {
        const string before = "r3k2r/8/8/8/8/8/8/R3K2R";
        const string afterWhiteCastle = "r3k2r/8/8/8/8/8/8/R4RK1";

        char? side = GameLogic.InferSideToMove(before, afterWhiteCastle);

        Assert.Equal('b', side);
    }

    [Fact]
    public void InferSideToMove_detects_black_kingside_castling()
    {
        const string before = "r3k2r/8/8/8/8/8/8/R3K2R";
        const string afterBlackCastle = "r4rk1/8/8/8/8/8/8/R3K2R";

        char? side = GameLogic.InferSideToMove(before, afterBlackCastle);

        Assert.Equal('w', side);
    }

    [Fact]
    public void BuildFen_uses_en_passant_dash_and_move_counters()
    {
        string fen = GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq");

        Assert.Equal($"{GameLogic.StartPlacement} w KQkq - 0 1", fen);
    }

    [Fact]
    public void BuildFen_includes_en_passant_square_and_custom_counters()
    {
        const string afterE4 = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR";

        string fen = GameLogic.BuildFen(afterE4, 'b', "KQkq", "e3", 5, 12);

        Assert.Equal($"{afterE4} b KQkq e3 5 12", fen);
    }

    [Fact]
    public void DerivePositionalCastling_reads_kings_and_rooks_on_home_squares()
    {
        Assert.Equal("KQkq", GameLogic.DerivePositionalCastling(GameLogic.StartPlacement));
        Assert.Equal("Qkq", GameLogic.DerivePositionalCastling("r3k2r/8/8/8/8/8/8/R3K3"));
        Assert.Equal("-", GameLogic.DerivePositionalCastling("8/8/8/4k3/8/8/8/4K3"));
    }

    [Fact]
    public void IntersectCastling_keeps_only_rights_present_in_both_fields()
    {
        Assert.Equal("Qk", GameLogic.IntersectCastling("KQk", "Qkq"));
        Assert.Equal("-", GameLogic.IntersectCastling("KQ", "kq"));
        Assert.Equal("-", GameLogic.IntersectCastling("-", "KQkq"));
        Assert.Equal("KQkq", GameLogic.IntersectCastling("KQkq", "KQkq"));
    }

    [Fact]
    public void AnalyzeTransition_reports_en_passant_target_when_capturable()
    {
        const string before = "4k3/8/8/8/3p4/8/4P3/4K3";
        const string after = "4k3/8/8/8/3pP3/8/8/4K3";

        var transition = GameLogic.AnalyzeTransition(before, after, 'w');

        Assert.True(transition.IsPawnMove);
        Assert.False(transition.IsCapture);
        Assert.Equal("e3", transition.EnPassantTarget);
    }

    [Fact]
    public void AnalyzeTransition_omits_en_passant_target_without_adjacent_enemy_pawn()
    {
        const string before = "4k3/8/8/8/8/8/4P3/4K3";
        const string after = "4k3/8/8/8/4P3/8/8/4K3";

        var transition = GameLogic.AnalyzeTransition(before, after, 'w');

        Assert.True(transition.IsPawnMove);
        Assert.Null(transition.EnPassantTarget);
    }

    [Fact]
    public void AnalyzeTransition_flags_captures_via_piece_count()
    {
        const string before = "4k3/p7/8/8/8/8/8/R3K3";
        const string after = "4k3/R7/8/8/8/8/8/4K3";

        var transition = GameLogic.AnalyzeTransition(before, after, 'w');

        Assert.True(transition.IsCapture);
        Assert.False(transition.IsPawnMove);
        Assert.Null(transition.EnPassantTarget);
    }

    [Fact]
    public void InferSideToMove_accepts_en_passant_capture_only_with_context()
    {
        const string afterPush = "4k3/8/8/3pP3/8/8/8/4K3";
        const string afterEpCapture = "4k3/8/3P4/8/8/8/8/4K3";

        Assert.Equal('b', GameLogic.InferSideToMove(afterPush, afterEpCapture, "d6"));
        Assert.Null(GameLogic.InferSideToMove(afterPush, afterEpCapture));
    }

    [Fact]
    public void IsValidPosition_accepts_start_position()
    {
        string fen = GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq");

        Assert.True(GameLogic.IsValidPosition(fen));
    }

    [Fact]
    public void IsValidPosition_rejects_missing_kings()
    {
        string fen = GameLogic.BuildFen("8/8/8/8/8/8/8/8", 'w', "-");

        Assert.False(GameLogic.IsValidPosition(fen));
    }

    [Fact]
    public void IsValidPosition_rejects_when_side_not_to_move_is_in_check()
    {
        const string blackInCheckButWhiteToMove = "4k3/8/8/8/8/8/8/K3R3 w - - 0 1";

        Assert.False(GameLogic.IsValidPosition(blackInCheckButWhiteToMove));
    }

    [Fact]
    public void PlacementToSquares_returns_all_squares_with_pieces_and_empty_values()
    {
        var squares = GameLogic.PlacementToSquares(GameLogic.StartPlacement);

        Assert.Equal(64, squares.Count);
        Assert.Equal('r', squares["a8"]);
        Assert.Equal('K', squares["e1"]);
        Assert.Null(squares["e4"]);
    }

    [Fact]
    public void PlacementToSquares_throws_on_malformed_rows()
    {
        Assert.Throws<FormatException>(() => GameLogic.PlacementToSquares("8/8/8/8/8/8/8"));
        Assert.Throws<FormatException>(() => GameLogic.PlacementToSquares("9/8/8/8/8/8/8/8"));
        Assert.Throws<FormatException>(() => GameLogic.PlacementToSquares("8/8/8/8/8/8/8/7x"));
    }

    [Fact]
    public void ChangedSquares_returns_square_names_that_differ()
    {
        const string afterE4 = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR";

        var changed = GameLogic.ChangedSquares(GameLogic.StartPlacement, afterE4);

        Assert.Equal(new[] { "e4", "e2" }, changed);
    }
}
