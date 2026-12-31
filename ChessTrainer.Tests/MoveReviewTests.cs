using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class MoveReviewTests
{
    private const string Start = GameLogic.StartPlacement + " w KQkq - 0 12";
    private const string AfterE4 = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 12";
    private static readonly PlayedMove White = new(Start, "e2e4", AfterE4, 'w');
    private static readonly PlayedMove Black = new(AfterE4, "g8f6",
        "rnbqkb1r/pppppppp/5n2/8/4P3/8/PPPP1PPP/RNBQKBNR w KQkq - 1 13", 'b');

    private static EngineLine Line(string move, int? cp = null, int? mate = null) =>
        new(move, cp, mate, 12, [move]);

    [Theory]
    [InlineData(0, "Excellent")]
    [InlineData(1.999, "Excellent")]
    [InlineData(2, "Good")]
    [InlineData(4.999, "Good")]
    [InlineData(5, "Inaccuracy")]
    [InlineData(9.999, "Inaccuracy")]
    [InlineData(10, "Mistake")]
    [InlineData(14.999, "Mistake")]
    [InlineData(15, "Blunder")]
    [InlineData(100, "Blunder")]
    public void Thresholds_use_unrounded_percentage_points(double loss, string grade) =>
        Assert.Equal(grade, MoveReview.GradeLoss(loss));

    [Fact]
    public void Root_score_takes_priority_and_better_line_is_numbered()
    {
        var best = Line("g1f3", 100) with { Pv = ["g1f3", "d7d5"] };
        var result = MoveReview.Create(White, [best, Line("e2e4", 0)], [Line("e7e5", 500)])!;
        Assert.Equal("12. e4", result.San);
        Assert.Equal(("Nf3", "12. Nf3 d5"), (result.BetterSan, result.BetterLine));
        Assert.Equal(("+1.0", "0.0"), (result.BestScore, result.PlayedScore));
        Assert.Equal(59.103, result.WinChanceBefore, 3);
        Assert.Equal(50, result.WinChanceAfter);
        Assert.Equal("Inaccuracy", result.Grade);
    }

    [Fact]
    public void Black_uses_mover_chances_and_white_score_for_the_reply()
    {
        var result = MoveReview.Create(Black, [Line("e7e5", 150)], [Line("e4e5", 250)])!;
        Assert.Equal("12... Nf6", result.San);
        Assert.Equal("12... e5", result.BetterLine);
        Assert.Equal(("-1.5", "+2.5"), (result.BestScore, result.PlayedScore));
        Assert.InRange(result.WinChanceBefore, 63, 64);
        Assert.InRange(result.WinChanceAfter, 28, 29);
        Assert.Equal("Blunder", result.Grade);
    }

    [Fact]
    public void Higher_played_estimate_has_no_loss()
    {
        var result = MoveReview.Create(White, [Line("d2d4", 10)], [Line("e7e5", -120)])!;
        Assert.Equal("+1.2", result.PlayedScore);
        Assert.Equal("Excellent", result.Grade);
    }

    [Fact]
    public void First_move_and_forced_move_offer_no_alternative()
    {
        var best = MoveReview.Create(White, [Line("e2e4", 30)])!;
        Assert.Equal("Best", best.Grade);
        Assert.Null(best.BetterSan);
        Assert.Null(best.BetterLine);
        var forced = new PlayedMove("7k/8/5K2/8/8/8/8/7R b - - 0 1", "h8g8",
            "6k1/8/5K2/8/8/8/8/7R w - - 1 2", 'b');
        var result = MoveReview.Create(forced, [Line("h8g8", -800)])!;
        Assert.Equal("Only move", result.Grade);
        Assert.Null(result.BetterSan);
        Assert.Null(result.BetterLine);
        Assert.Null(result.Note);
    }

    [Fact]
    public void Terminal_board_distinguishes_mate_and_stalemate()
    {
        const string fen = "7k/8/5KQ1/8/8/8/8/8 w - - 0 1";
        var mate = new PlayedMove(fen, "g6g7", "7k/6Q1/5K2/8/8/8/8/8 b - - 1 1", 'w');
        var result = MoveReview.Create(mate, [Line("g6h6", 600)], [])!;
        Assert.Equal("Best", result.Grade);
        Assert.Equal(100, result.WinChanceAfter);
        Assert.Null(result.BetterSan);
        var draw = new PlayedMove(fen, "g6f7", "7k/5Q2/5K2/8/8/8/8/8 b - - 1 1", 'w');
        var stalemate = MoveReview.Create(draw, [Line("g6g7", mate: 1)], [])!;
        Assert.Equal("0.0", stalemate.PlayedScore);
        Assert.Equal(50, stalemate.WinChanceAfter);
        Assert.Equal("Blunder", stalemate.Grade);
        Assert.Equal("Missed mate in 1", stalemate.Note);
    }

    [Fact]
    public void Mate_sign_depends_on_which_position_was_scored()
    {
        var miss = MoveReview.Create(White, [Line("d2d4", mate: 3), Line("e2e4", 100)])!;
        Assert.Equal(("Missed mate in 3", "#3", 100d), (miss.Note, miss.BestScore, miss.WinChanceBefore));
        var allows = MoveReview.Create(Black, [Line("e7e5", 20)], [Line("e4e5", mate: 2)])!;
        Assert.Equal(("Allows mate in 2", "#2", 0d), (allows.Note, allows.PlayedScore, allows.WinChanceAfter));
        var rootLoss = MoveReview.Create(White, [Line("d2d4", 5), Line("e2e4", mate: -4)])!;
        Assert.Equal(("Allows mate in 4", "#-4"), (rootLoss.Note, rootLoss.PlayedScore));
        var stillLost = MoveReview.Create(White, [Line("d2d4", mate: -4), Line("e2e4", mate: -2)])!;
        Assert.Null(stillLost.Note);
        foreach (int mate in new[] { -3, 0 })
        {
            var win = MoveReview.Create(Black, [Line("e7e5", mate: 2)], [Line("e4e5", mate: mate)])!;
            Assert.Equal(100, win.WinChanceAfter);
            Assert.Equal($"#-{Math.Abs(mate)}", win.PlayedScore);
            Assert.Null(win.Note);
        }
        Assert.Equal(0, MoveReview.Create(White, [Line("e2e4", mate: 0)])!.WinChanceAfter);
    }

    [Fact]
    public void Missing_evaluation_is_not_a_draw()
    {
        Assert.Null(MoveReview.Create(White, []));
        Assert.Null(MoveReview.Create(White, [Line("e2e4")]));
        Assert.Null(MoveReview.Create(White, [Line("d2d4", 0), Line("e2e4")], [Line("e7e5", 30)]));
        Assert.Null(MoveReview.Create(White, [Line("d2d4", 0)], []));
        Assert.Null(MoveReview.Create(White, [Line("d2d4", 0)], [Line("e7e5")]));
    }
}
