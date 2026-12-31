using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public sealed class StockfishFactAttribute : FactAttribute
{
    public StockfishFactAttribute()
    {
        try
        {
            StockfishEngine.ResolveStockfishPath();
        }
        catch (FileNotFoundException ex)
        {
            Skip = ex.Message;
        }
    }
}

public class EngineTests
{
    // The 20 legal first moves from the standard starting position.
    private static readonly HashSet<string> LegalFirstMoves = new()
    {
        "a2a3", "a2a4", "b2b3", "b2b4", "c2c3", "c2c4", "d2d3", "d2d4",
        "e2e3", "e2e4", "f2f3", "f2f4", "g2g3", "g2g4", "h2h3", "h2h4",
        "b1a3", "b1c3", "g1f3", "g1h3",
    };

    [Fact]
    public void Parses_depth_index_signed_score_and_every_ply()
    {
        const string info = "info depth 19 seldepth 24 multipv 2 score cp -123 nodes 600 pv e7e5 g1f3 d7d5";
        Assert.True(StockfishEngine.TryParseInfo(info, out int index, out var line));
        Assert.Equal(2, index);
        Assert.Equal(19, line.Depth);
        Assert.Equal(-123, line.ScoreCp);
        Assert.Null(line.MateIn);
        Assert.Equal("e7e5", line.Move);
        Assert.Equal(["e7e5", "g1f3", "d7d5"], line.Pv);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-2)]
    public void Mate_keeps_sign_and_zero(int mate)
    {
        Assert.True(StockfishEngine.TryParseInfo($"info depth 3 score mate {mate} pv a7a8q", out int index, out var line));
        Assert.Equal(1, index);
        Assert.Null(line.ScoreCp);
        Assert.Equal(mate, line.MateIn);
    }

    [Fact]
    public void Missing_score_does_not_turn_into_equal()
    {
        Assert.True(StockfishEngine.TryParseInfo("info depth 4 multipv 1 pv e2e4", out _, out var line));
        Assert.Null(line.ScoreCp);
        Assert.Null(line.MateIn);
        Assert.Equal(["e2e4"], line.Pv);
    }

    [Theory]
    [InlineData("info depth 4 multipv 1 score cp 10 lowerbound pv e2e4")]
    [InlineData("info depth 4 multipv 1 score mate -2 upperbound pv e2e4")]
    [InlineData("info depth 4 multipv 1 score cp 10 pv")]
    [InlineData("info depth 4 multipv 1 score cp pv e2e4")]
    [InlineData("info depth 4 multipv 0 pv e2e4")]
    [InlineData("info depth 4 multipv 1 pv e2e4 xyz")]
    [InlineData("info string depth 4 multipv 1 pv e2e4")]
    public void Bounds_and_incomplete_lines_are_ignored(string text) =>
        Assert.False(StockfishEngine.TryParseInfo(text, out _, out _));

    [Fact]
    public void Reordered_partial_iteration_fills_duplicate_slot_without_using_bound_scores()
    {
        var lines = new StockfishEngine.MultiPvLines();
        lines.Observe("info depth 18 multipv 1 score cp 24 pv d2d4 d7d5");
        lines.Observe("info depth 18 multipv 2 score cp 23 pv e2e4 e7e5");
        lines.Observe("info depth 18 multipv 3 score cp 21 pv g1f3 c7c5");
        lines.Observe("info depth 19 multipv 1 score cp 24 pv d2d4 g8f6");
        lines.Observe("info depth 19 multipv 2 score cp 21 pv g1f3 d7d5");
        lines.Observe("info depth 19 multipv 3 score cp 17 upperbound pv e2e4 e7e5");

        var result = lines.Top(3);
        Assert.Equal(["d2d4", "g1f3", "e2e4"], result.Select(line => line.Move));
        Assert.Equal(["d2d4", "g8f6"], result[0].Pv);
        Assert.Equal(19, result[1].Depth);
        Assert.Equal(18, result[2].Depth);
        Assert.Equal(23, result[2].ScoreCp);
    }

    [Fact]
    public void Limited_mode_uses_only_info_for_the_final_move()
    {
        var expected = new EngineLine("d2d4", 12, null, 7, ["d2d4", "d7d5"]);
        var candidates = new Dictionary<string, EngineLine>
        {
            ["d2d4"] = expected,
            ["e2e4"] = new("e2e4", 40, null, 8, ["e2e4"]),
        };
        Assert.Same(expected, StockfishEngine.SelectBestLine("bestmove d2d4 ponder d7d5", candidates));
        var fallback = StockfishEngine.SelectBestLine("bestmove g1f3", candidates);
        Assert.NotNull(fallback);
        Assert.Equal(["g1f3"], fallback.Pv);
        Assert.Null(fallback.ScoreCp);
        Assert.Null(fallback.MateIn);
        Assert.Null(StockfishEngine.SelectBestLine("bestmove (none)", candidates));
        Assert.Null(StockfishEngine.SelectBestLine("bestmove 0000", candidates));
    }

    [Fact]
    public void Candidates_require_each_CPU_feature_and_preserve_hint_priority()
    {
        const string hint = "explicit-avx512icl.exe";
        static string File(string suffix) => Path.Combine("stockfish", $"stockfish-windows-x86-64{suffix}.exe");
        string universal = File("-universal");
        string plain = File("");
        string avx2 = File("-avx2");
        string vnni = File("-vnni512");
        string icl = File("-avx512icl");

        Assert.Equal([hint, universal, icl, vnni, avx2, plain], StockfishEngine.StockfishCandidates(hint, true, true, -1, -1));
        Assert.Equal([hint, universal, plain], StockfishEngine.StockfishCandidates(hint, false, false, -1, -1));
        Assert.Equal([universal, avx2, plain], StockfishEngine.StockfishCandidates(null, true, false, -1, -1));
        Assert.Equal([universal, avx2, plain], StockfishEngine.StockfishCandidates(null, true, true, -1, ~(1 << 11)));
        Assert.Equal([universal, vnni, avx2, plain], StockfishEngine.StockfishCandidates(null, true, true, ~(1 << 21), -1));
        foreach (int bit in new[] { 1, 6, 12, 14 })
            Assert.Equal([universal, vnni, avx2, plain], StockfishEngine.StockfishCandidates(null, true, true, -1, ~(1 << bit)));
    }

    [StockfishFact]
    public void Review_search_changes_strength_only_when_limited_and_restores_before_ready()
    {
        const string fen = GameLogic.StartPlacement + " w KQkq - 0 1";
        foreach (bool limited in new[] { false, true })
        {
            var commands = new List<string>();
            using var engine = new StockfishEngine(null, new EngineOptions(limited, 1600, Threads: 1, HashMb: 32),
                TimeSpan.FromSeconds(10), commands.Add);
            commands.Clear();
            engine.AnalyzeFullStrength(fen, 100, 3, CancellationToken.None);
            var expected = new List<string>
            {
                "setoption name MultiPV value 3", "isready", $"position fen {fen}", "go movetime 100",
                "setoption name MultiPV value 1", "isready",
            };
            if (limited)
            {
                expected.Insert(0, "setoption name UCI_LimitStrength value false");
                expected.Insert(expected.Count - 1, "setoption name UCI_LimitStrength value true");
            }
            Assert.Equal(expected, commands);
            if (limited)
                Assert.Single(engine.GetRecommendedMoves(fen, 100));
        }
    }

    [StockfishFact]
    public void Review_distinguishes_taking_an_undefended_queen_from_hanging_our_own()
    {
        const string fen = "6k1/8/8/3q4/8/8/8/3Q2K1 w - - 0 1";
        var capture = new PlayedMove(fen, "d1d5", "6k1/8/8/3Q4/8/8/8/6K1 b - - 0 1", 'w');
        var blunder = new PlayedMove(fen, "d1d4", "6k1/8/8/3q4/3Q4/8/8/6K1 b - - 1 1", 'w');
        using var engine = new StockfishEngine(options: new EngineOptions(true, 1400, Threads: 1, HashMb: 32));
        var lines = engine.AnalyzeFullStrength(fen, 250, 3, CancellationToken.None);
        Assert.Equal(capture.Uci, lines[0].Move);
        Assert.Equal("Best", MoveReview.Create(capture, lines)!.Grade);
        var reply = engine.AnalyzeFullStrength(blunder.FenAfter, 200, 3, CancellationToken.None);
        Assert.Equal("Blunder", MoveReview.Create(blunder, lines, reply)!.Grade);
    }

    [StockfishFact]
    public void Cancellation_during_review_does_not_wait_for_option_resets()
    {
        using var cancellation = new CancellationTokenSource();
        var commands = new List<string>();
        using var engine = new StockfishEngine(null, new EngineOptions(true, Threads: 1, HashMb: 32),
            TimeSpan.FromSeconds(10), command =>
            {
                commands.Add(command);
                if (command.StartsWith("go ", StringComparison.Ordinal))
                    cancellation.Cancel();
            });
        Assert.ThrowsAny<OperationCanceledException>(() => engine.AnalyzeFullStrength(
            GameLogic.StartPlacement + " w KQkq - 0 1", 30000, 3, cancellation.Token));
        Assert.Equal("go movetime 30000", commands[^1]);
    }

    [StockfishFact]
    public void Unsupported_fens_never_reach_stockfish_and_the_same_client_remains_usable()
    {
        var commands = new List<string>();
        using var engine = new StockfishEngine(null, new EngineOptions(Threads: 1, HashMb: 16),
            TimeSpan.FromSeconds(10), commands.Add);
        Assert.Null(engine.GetBestMove(GameLogic.StartPlacement + " w KQkq - 100000 1", 50));
        Assert.Empty(engine.GetTopMoves("4k3/8/8/8/8/P7/PPPPPPPP/4K3 w - - 0 1", 50));
        Assert.Empty(engine.GetTopMoves("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNQQKBNR w KQkq - 0 1", 50));
        Assert.DoesNotContain(commands, c => c.StartsWith("position "));
        var move = engine.GetBestMove(GameRecord.StandardStart, 50);
        Assert.NotNull(move);
        Assert.Contains(move, LegalFirstMoves);
    }

    [StockfishFact]
    public void Handshake_sets_resources_and_only_starts_one_game_across_searches()
    {
        var commands = new List<string>();
        using var engine = new StockfishEngine(null, new EngineOptions(Threads: 1, HashMb: 32),
            TimeSpan.FromSeconds(10), commands.Add);
        Assert.Equal(["uci", "setoption name Threads value 1", "setoption name Hash value 32",
            "setoption name UCI_LimitStrength value false", "ucinewgame", "isready"], commands);

        const string fen = Core.Chess.GameLogic.StartPlacement + " w KQkq - 0 1";
        engine.GetBestMove(fen, 50);
        engine.GetTopMoves(fen, 50);
        Assert.Equal(2, commands.Count(command => command.StartsWith("go ")));
        Assert.Single(commands, command => command == "ucinewgame");
    }

    [StockfishFact]
    public void Cancelling_a_long_search_interrupts_the_wait_and_disposes_promptly()
    {
        const string fen = Core.Chess.GameLogic.StartPlacement + " w KQkq - 0 1";
        foreach (bool limited in new[] { false, true })
        {
            using var cancellation = new CancellationTokenSource();
            var watch = new System.Diagnostics.Stopwatch();
            using (IEngineClient engine = new StockfishEngine(null,
                new EngineOptions(LimitStrength: limited, Threads: 1, HashMb: 32),
                TimeSpan.FromSeconds(10), command =>
                {
                    if (command == "go movetime 30000")
                    {
                        watch.Start();
                        cancellation.CancelAfter(200);
                    }
                }))
            {
                var error = Assert.ThrowsAny<OperationCanceledException>(() =>
                    engine.GetRecommendedMoves(fen, 30_000, cancellationToken: cancellation.Token));
                Assert.Equal(cancellation.Token, error.CancellationToken);
            }

            Assert.True(watch.IsRunning);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"Search and disposal took {watch.Elapsed}.");
        }
    }

    [StockfishFact]
    public void Engine_returns_legal_move_from_startpos()
    {
        using var engine = new StockfishEngine();
        var move = engine.GetBestMove(
            "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", 300);

        Assert.NotNull(move);
        Assert.Contains(move, LegalFirstMoves);
    }

    [StockfishFact]
    public void Engine_returns_null_for_invalid_bestmove_position()
    {
        using var engine = new StockfishEngine();
        var move = engine.GetBestMove("8/8/8/8/8/8/8/8 w - - 0 1", 100);

        Assert.Null(move);
    }

    [StockfishFact]
    public void Engine_returns_top_three_legal_distinct_moves_from_startpos()
    {
        using var engine = new StockfishEngine();
        var moves = engine.GetTopMoves(
            "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
            moveTimeMs: 600,
            n: 3);

        Assert.Equal(3, moves.Count);
        Assert.Equal(moves.Count, moves.DistinctBy(m => m.Move, StringComparer.Ordinal).Count());
        Assert.All(moves, line =>
        {
            Assert.Contains(line.Move, LegalFirstMoves);
            Assert.Equal(line.Move, line.Pv[0]);
            Assert.True(line.Depth > 0);
            Assert.NotNull(line.ScoreCp);
        });
    }

    [StockfishFact]
    public void Full_strength_recommended_moves_keep_multipv_suggestions()
    {
        using var engine = new StockfishEngine(options: new EngineOptions());
        var moves = engine.GetRecommendedMoves(
            "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
            moveTimeMs: 600,
            n: 3);

        Assert.Equal(3, moves.Count);
        Assert.Equal(moves.Count, moves.DistinctBy(m => m.Move, StringComparer.Ordinal).Count());
        Assert.All(moves, line =>
        {
            Assert.Contains(line.Move, LegalFirstMoves);
            Assert.Equal(line.Move, line.Pv[0]);
            Assert.True(line.Depth > 0);
            Assert.NotNull(line.ScoreCp);
        });
    }

    [StockfishFact]
    public void Elo_limited_recommended_moves_use_single_final_bestmove()
    {
        using var engine = new StockfishEngine(options: new EngineOptions(true, 1600));
        var moves = engine.GetRecommendedMoves(
            "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1",
            moveTimeMs: 600,
            n: 3);

        var move = Assert.Single(moves);
        Assert.Contains(move.Move, LegalFirstMoves);
        Assert.Equal(move.Move, move.Pv[0]);
    }

    [StockfishFact]
    public void Engine_returns_empty_top_moves_for_invalid_position()
    {
        using var engine = new StockfishEngine();
        var moves = engine.GetTopMoves("8/8/8/8/8/8/8/8 w - - 0 1", 100, 3);

        Assert.Empty(moves);
    }

    [Fact]
    public void Engine_throws_when_process_never_answers_uci_handshake()
    {
        // cmd.exe accepts stdin and writes a banner, but never answers "uciok",
        // which simulates a hung/incompatible engine binary (FIX Phase 1.1).
        string fakeEngine = Path.Combine(Environment.SystemDirectory, "cmd.exe");

        Assert.Throws<EngineUnresponsiveException>(() =>
        {
            using var engine = new StockfishEngine(
                fakeEngine,
                new EngineOptions(),
                handshakeTimeout: TimeSpan.FromMilliseconds(1500));
        });
    }

    [Fact]
    public void Full_strength_options_disable_limit_strength_without_skill_level()
    {
        var commands = StockfishEngine.BuildStrengthOptionCommands(new EngineOptions());

        Assert.Equal(["setoption name UCI_LimitStrength value false"], commands);
        Assert.DoesNotContain(commands, command => command.Contains("Skill Level", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(commands, command => command.Contains("UCI_Elo", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Elo_limited_options_emit_limit_strength_and_clamped_uci_elo_without_skill_level()
    {
        var commands = StockfishEngine.BuildStrengthOptionCommands(new EngineOptions(true, 1800));

        Assert.Equal(
            [
                "setoption name UCI_LimitStrength value true",
                "setoption name UCI_Elo value 1800",
            ],
            commands);
        Assert.DoesNotContain(commands, command => command.Contains("Skill Level", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Elo_limited_options_clamp_to_stockfish_supported_range()
    {
        var low = StockfishEngine.BuildStrengthOptionCommands(new EngineOptions(true, 100));
        var high = StockfishEngine.BuildStrengthOptionCommands(new EngineOptions(true, 9999));

        Assert.Contains($"setoption name UCI_Elo value {ChessTrainer.Core.Config.AppConfig.MinEngineElo}", low);
        Assert.Contains($"setoption name UCI_Elo value {ChessTrainer.Core.Config.AppConfig.MaxEngineElo}", high);
    }
}
