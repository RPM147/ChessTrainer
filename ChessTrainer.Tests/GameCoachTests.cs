using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Coaching;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class GameCoachTests
{
    [Theory]
    [InlineData("3q3k/8/4N3/8/8/8/8/4K3", "e6", false)]
    [InlineData("3q1k2/8/4N3/8/8/8/8/4K3", "e6", true)]
    [InlineData("4k3/8/3r1q2/4P3/8/8/8/4K3", "e5", true)]
    [InlineData("4k3/8/3r1q2/4p3/8/8/8/4K3", "e5", false)]
    [InlineData("4k3/8/8/4p3/3R1Q2/8/8/4K3", "e5", true)]
    [InlineData("3q1K2/8/4N3/8/8/8/8/4k3", "e6", false)]
    public void Fork_requires_two_enemy_targets_in_the_attack_pattern(string board, string square, bool fork)
    {
        Assert.Equal(fork, Tactics.Find(board, square).Any(t => t.Kind == Motif.Fork));
    }

    [Theory]
    [InlineData("4k3/4r3/8/8/8/8/8/K3R3", "e1", Motif.Pin, "rook on e7", "king on e8")]
    [InlineData("4q3/4k3/8/8/8/8/8/K3R3", "e1", Motif.Skewer, "king on e7", "queen on e8")]
    [InlineData("k7/8/8/1b6/8/3N4/4Q3/7K", "b5", Motif.Pin, "knight on d3", "queen on e2")]
    public void Sliding_motifs_report_front_and_rear_targets(string board, string square,
        Motif kind, string front, string rear)
    {
        var tactic = Assert.Single(Tactics.Find(board, square));
        Assert.Equal(kind, tactic.Kind);
        Assert.Contains(front, tactic.Description);
        Assert.Contains(rear, tactic.Description);
    }

    [Theory]
    [InlineData("4k3/4r3/4P3/8/8/8/8/K3R3")]
    [InlineData("4k3/4R3/8/8/8/8/8/K3R3")]
    [InlineData("4K3/4r3/8/8/8/8/k7/4R3")]
    [InlineData("k3r3/4r3/8/8/8/8/8/K3R3")]
    [InlineData("4k3/4r3/8/8/8/8/8/K3B3")]
    public void Blockers_wrong_direction_and_equal_targets_do_not_create_pins_or_skewers(string board) =>
        Assert.Empty(Tactics.Find(board, "e1"));

    [Theory]
    [InlineData(10, GamePhase.Opening)]
    [InlineData(11, GamePhase.Middlegame)]
    public void Phase_uses_the_move_number_before_the_move(int number, GamePhase phase)
    {
        Assert.Equal(phase, GameCoach.PhaseOf($"{GameLogic.StartPlacement} b KQkq - 0 {number}"));
        Assert.Equal(GamePhase.Endgame, GameCoach.PhaseOf("7k/8/5KQ1/8/8/8/8/8 w - - 0 1"));
    }

    [Fact]
    public void Stats_and_puzzles_follow_the_chosen_side_and_ignore_ungraded_moves()
    {
        var game = Pgn.Parse("1. e4 e5 2. Nf3 *");
        var best = new EngineLine("c7c5", 100, null, 10, ["c7c5", "g1f3"]);
        var reply = new EngineLine("g1f3", 250, null, 10, ["g1f3"]);
        var review = MoveReview.Create(game.Moves[1].Move, [best], [reply])!;
        var point = new PositionReview(2, "+2.5", 75, review) { Advice = MoveAdvice.Create(review, reply) };
        var report = new[] { new PositionReview(1, "?", null, null), point, point };
        var black = GameCoach.ForPlayer(report, 'b');
        var opening = black.Stats.Single(s => s.Phase == GamePhase.Opening);
        Assert.Equal(2, opening.Graded);
        Assert.Equal(2, opening.Errors);
        Assert.Equal(review.WinChanceBefore - review.WinChanceAfter, opening.MeanLoss);
        var puzzle = Assert.Single(black.Puzzles);
        Assert.Equal(game.FenAt(1), puzzle.Fen);
        Assert.Equal("c7c5", puzzle.Solution);
        Assert.Contains("Black", puzzle.Explanation);
        Assert.Contains("Nf3", puzzle.Explanation);
        Assert.Equal(Answer.Correct, puzzle.Check("c5"));
        Assert.Equal(Answer.Correct, puzzle.Check("C7C5"));
        Assert.Equal(Answer.Illegal, puzzle.Check("e4"));
        Assert.Equal(Answer.Different, puzzle.Check("e5"));
        var white = GameCoach.ForPlayer(report, 'w');
        Assert.Empty(white.Puzzles);
        Assert.All(white.Stats, s => Assert.Null(s.MeanLoss));
    }

    [Fact]
    public void Legal_recommendation_is_replayed_before_explaining_the_fork()
    {
        var game = Pgn.Parse("[FEN \"3q1k2/8/8/2N5/8/8/8/K7 w - - 0 17\"]\n17. Nb3 *");
        var review = MoveReview.Create(game.Moves[0].Move,
            [new EngineLine("c5e6", 400, null, 12, ["c5e6"])],
            [new EngineLine("d8d3", 0, null, 12, ["d8d3"])])!;
        var advice = MoveAdvice.Create(review, null)!;
        Assert.Equal("Fork", advice.Topic);
        Assert.Contains("queen on d8", advice.Explanation);
        Assert.Contains("king on f8", advice.Explanation);
    }

    [Fact]
    public void A_different_immediate_checkmate_also_solves_the_puzzle()
    {
        var puzzle = new PracticePuzzle("7k/8/6K1/8/8/8/R7/1R6 w - - 0 1", "a2a8", "Ra8#",
            "Checkmate", "Mate", "1. Ra8#", 50);
        Assert.Equal(Answer.Correct, puzzle.Check("Ra8#"));
        Assert.Equal(Answer.AlternateMate, puzzle.Check("Rb8#"));
    }

    [Fact]
    public void Promotion_requires_the_correct_piece_and_accepts_san_or_uci()
    {
        var puzzle = new PracticePuzzle("7k/8/8/8/8/8/5pp1/K7 b - - 0 37", "g2g1q", "g1=Q+",
            "Position", "Promote", "37... g1=Q+", 20);
        Assert.Equal(Answer.Correct, puzzle.Check("g1=Q"));
        Assert.Equal(Answer.Correct, puzzle.Check("g2g1q"));
        Assert.Equal(Answer.Different, puzzle.Check("g2g1n"));
        Assert.Equal(Answer.Illegal, puzzle.Check("g2g1"));
    }

    [StockfishFact]
    public void Full_report_generates_a_missed_mate_puzzle_from_the_position_before_stalemate()
    {
        var game = Pgn.Parse("[FEN \"7k/8/5KQ1/8/8/8/8/8 w - - 0 1\"]\n1. Qf7");
        using var engine = new StockfishEngine(options: new EngineOptions(Threads: 1, HashMb: 16));
        var report = GameAnalyzer.Analyze(game, engine, 150, default);
        var coach = GameCoach.ForPlayer(report, 'w');
        Assert.Equal(1, coach.Stats.Single(s => s.Phase == GamePhase.Endgame).MissedMates);
        var puzzle = Assert.Single(coach.Puzzles);
        Assert.Equal(game.StartFen, puzzle.Fen);
        Assert.Equal("Checkmate", puzzle.Topic);
        Assert.Contains("Missed mate in 1", puzzle.Explanation);
        Assert.Equal(Answer.Correct, puzzle.Check("Qg7#"));
        Assert.Equal(Answer.Different, puzzle.Check("Qf7"));
    }
}
