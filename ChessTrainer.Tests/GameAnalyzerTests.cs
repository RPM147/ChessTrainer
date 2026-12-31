using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class GameAnalyzerTests
{
    private sealed class Script(params EngineLine?[] responses) : IEngineClient
    {
        public List<string> Seen { get; } = [];
        public Action? DuringSearch { get; init; }

        public IReadOnlyList<EngineLine> AnalyzeFullStrength(string fen, int moveTimeMs, int n, CancellationToken token)
        {
            Assert.Equal(150, moveTimeMs);
            Assert.Equal(1, n);
            Seen.Add(fen);
            DuringSearch?.Invoke();
            return responses[Seen.Count - 1] is { } line ? [line] : [];
        }

        public IReadOnlyList<EngineLine> GetRecommendedMoves(string fen, int moveTimeMs, int n, CancellationToken token) =>
            throw new InvalidOperationException("Game review must be full strength.");

        public void Dispose() { }
    }

    private static EngineLine Line(string move, int? cp = null, int? mate = null) => new(move, cp, mate, 10, [move]);

    [Fact]
    public void A_fork_is_distinguished_in_the_suggested_reply_and_the_actual_game()
    {
        var game = Pgn.Parse("[FEN \"k7/8/8/8/2n5/8/7P/3Q1K2 w - - 0 1\"]\n1. h3 Ne3+ *");
        using var engine = new Script(Line("d1d4", 200), Line("c4e3", 300), Line("f1e2", -300));
        var points = GameAnalyzer.Analyze(game, engine, 150, default);
        Assert.Empty(points[1].PlayedTactics);
        var advice = points[1].Advice!;
        Assert.Equal("Fork", advice.Topic);
        Assert.Contains("Ne3+", advice.Explanation);
        Assert.Contains("queen on d1", advice.Explanation);
        Assert.Equal(advice.TacticsFound.Single(), points[2].PlayedTactics.Single());
        Assert.Null(points[2].Advice);
    }

    [Fact]
    public void Scores_stay_white_relative_and_black_errors_use_the_next_root()
    {
        var game = Pgn.Parse("1. e4 e5 1-0");
        using var engine = new Script(Line("e2e4", 0), Line("c7c5", 100), Line("g1f3", 250));
        var points = GameAnalyzer.Analyze(game, engine, 150, default);
        Assert.Equal(Enumerable.Range(0, 3).Select(game.FenAt), engine.Seen);
        Assert.Equal(["0.0", "-1.0", "+2.5"], points.Select(p => p.Score));
        Assert.Null(points[0].Review);
        Assert.Equal("Best", points[1].Review!.Grade);
        Assert.True(points[1].WhiteChance < 50);
        Assert.True(points[2].WhiteChance > 50);
        Assert.Equal(2, points.Single(p => p.IsError).Ply);
        Assert.Equal("Blunder", points[2].Review!.Grade);
        Assert.Equal("1... c5", points[2].Review!.BetterLine);
        Assert.DoesNotContain(points, p => p.MissedMate);
    }

    [Theory]
    [InlineData("Qf7", "Draw", 50, true)]
    [InlineData("Qg7#", "Mate", 100, false)]
    public void Terminal_boards_need_no_search_and_stalemate_can_miss_mate(
        string san, string score, double chance, bool missed)
    {
        var game = Pgn.Parse($"[FEN \"7k/8/5KQ1/8/8/8/8/8 w - - 0 1\"]\n1. {san}");
        using var engine = new Script(Line("g6g7", mate: 1));
        var points = GameAnalyzer.Analyze(game, engine, 150, default);
        Assert.Single(engine.Seen);
        Assert.Equal(score, points[1].Score);
        Assert.Equal(chance, points[1].WhiteChance);
        Assert.Equal(missed, points[1].MissedMate);
        Assert.Equal("1. " + san, points[1].Review!.San);
        Assert.Equal(san, Pgn.Parse(Pgn.Write(game)).Moves[0].San);
        if (missed)
        {
            Assert.Equal(1, points[1].Review!.MissedMateIn);
            Assert.Equal("1. Qg7#", points[1].Review!.BetterLine);
        }
    }

    [Fact]
    public void Retaining_a_forced_mate_is_not_a_miss_and_unknown_evaluation_is_a_gap()
    {
        var game = Pgn.Parse("1. e4 e5 *");
        using var engine = new Script(Line("d2d4", mate: 2), Line("c7c5", mate: -4), null);
        var points = GameAnalyzer.Analyze(game, engine, 150, default);
        Assert.False(points[1].MissedMate);
        Assert.Equal(100, points[1].WhiteChance);
        Assert.Null(points[2].WhiteChance);
        Assert.Null(points[2].Review);
        Assert.False(points[2].IsError);
    }

    [Fact]
    public void Late_answer_after_cancellation_is_discarded_and_remaining_positions_are_skipped()
    {
        using var owner = new CancellationTokenSource();
        using var engine = new Script(Line("e2e4", 10)) { DuringSearch = owner.Cancel };
        Assert.Throws<OperationCanceledException>(() =>
            GameAnalyzer.Analyze(Pgn.Parse("1. e4 e5"), engine, 150, owner.Token));
        Assert.Single(engine.Seen);
    }

    [StockfishFact]
    public void Stockfish_reviews_both_sides_and_the_final_mate()
    {
        var game = Pgn.Parse("1. f3 e5 2. g4 Qh4# 0-1");
        using var engine = new StockfishEngine(options: new EngineOptions(true, Threads: 1, HashMb: 16));
        var points = GameAnalyzer.Analyze(game, engine, 100, default);
        Assert.Equal(5, points.Count);
        Assert.All(points.Skip(1), p => Assert.NotNull(p.Review));
        Assert.Equal("Best", points[^1].Review!.Grade);
        Assert.Equal(0, points[^1].WhiteChance);
        Assert.Equal("#-1", points[^2].Score);
    }
}
