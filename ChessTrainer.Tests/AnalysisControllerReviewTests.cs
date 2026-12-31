using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public partial class AnalysisControllerTests
{
    private const string Start = GameLogic.StartPlacement;
    private const string E4 = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR";
    private const string D4 = "rnbqkbnr/pppppppp/8/8/3P4/8/PPP1PPPP/RNBQKBNR";

    private static EngineLine Scored(string move, int? cp = 20) => new(move, cp, null, 8, [move]);

    private sealed class ReviewEngine : IEngineClient
    {
        public List<string> Log { get; } = [];
        public List<(string Fen, int Time, int N)> Searches { get; } = [];
        public Func<string, EngineLine> Normal { get; init; } =
            fen => fen.StartsWith(Start) ? Scored("e2e4") : Scored("e7e5");
        public Func<string, CancellationToken, EngineLine> Full { get; init; } =
            (fen, _) => fen.StartsWith(Start) ? Scored("d2d4", 200) : Scored("e7e5", 100);

        public IReadOnlyList<EngineLine> GetRecommendedMoves(string fen, int moveTimeMs, int n, CancellationToken token)
        {
            Log.Add("normal");
            return [Normal(fen)];
        }

        public IReadOnlyList<EngineLine> AnalyzeFullStrength(string fen, int moveTimeMs, int n, CancellationToken token)
        {
            Log.Add("full");
            Searches.Add((fen, moveTimeMs, n));
            return [Full(fen, token)];
        }

        public void Dispose() { }
    }

    private static Task Observe(AnalysisController controller, GameState state, IEngineClient engine, string placement) =>
        controller.TickAsync(new FakeVision(() => ConfidentResult(placement)), engine, state, CancellationToken.None);

    [Fact]
    public async Task Review_follows_show_and_ignores_opponent_and_opponent_takeback()
    {
        var engine = new ReviewEngine { Normal = fen => fen.StartsWith(Start) ? Scored("d2d4", 150) : Scored("e7e5", 100) };
        var overlay = new FakeOverlay { OnShow = () => engine.Log.Add("show"), OnClear = () => engine.Log.Add("clear") };
        var controller = NewController(overlay);
        var reviews = new List<MoveReview?>();
        var statuses = new List<string>();
        controller.StatusChanged += statuses.Add;
        controller.ReviewChanged += review =>
        {
            reviews.Add(review);
            engine.Log.Add("review");
        };
        var state = new GameState('w', confirmFrames: 1);
        await Observe(controller, state, engine, Start);
        await Observe(controller, state, engine, E4);
        Assert.Equal(["normal", "show", "clear", "normal", "show", "review"], engine.Log);
        var review = Assert.Single(reviews)!;
        Assert.Equal(("e2e4", "-1.0", "d4"), (review.Move.Uci, review.PlayedScore, review.BetterSan));
        Assert.DoesNotContain(statuses, s => s.Contains("d4"));
        await Observe(controller, state, engine, MidGame);
        await Observe(controller, state, engine, E4);
        Assert.Single(reviews);
        Assert.Empty(engine.Searches);
        Assert.Equal(2, overlay.ClearCount);
    }

    [Fact]
    public async Task Unknown_promotion_clears_the_review_without_searching_for_it()
    {
        var engine = new ReviewEngine();
        var controller = NewController(new FakeOverlay());
        var reviews = new List<MoveReview?>();
        controller.ReviewChanged += reviews.Add;
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        await Observe(controller, state, engine, "7k/P5pp/8/8/r7/8/2q2PPP/R5K1");
        await Observe(controller, state, engine, "r6k/6pp/8/8/8/8/2q2PPP/R5K1");
        Assert.Null(Assert.Single(reviews));
        Assert.Empty(engine.Searches);
    }

    [Fact]
    public async Task Limited_review_uses_separate_full_entries_and_caches_both_across_attempts()
    {
        var engine = new ReviewEngine();
        var overlay = new FakeOverlay { OnShow = () => engine.Log.Add("show") };
        var controller = new AnalysisController(TestConfig() with { EngineLimitStrength = true, EngineMoveTimeMs = 2000 },
            overlay, captureRegion: _ => TestFrame());
        var reviews = new List<MoveReview?>();
        controller.ReviewChanged += reviews.Add;
        var state = new GameState('w', confirmFrames: 1);
        await Observe(controller, state, engine, Start);
        await Observe(controller, state, engine, E4);
        Assert.Equal(["normal", "show", "normal", "show", "full", "full"], engine.Log);
        var first = Assert.Single(reviews)!;
        Assert.Equal("Blunder", first.Grade);
        Assert.Equal([(first.Move.FenBefore, 1000, 3), (first.Move.FenAfter, 1000, 3)], engine.Searches);
        await Observe(controller, state, engine, Start);
        Assert.Equal(first with { TakenBack = true }, reviews[1]);
        Assert.Equal("e2e4", Assert.Single(overlay.LastAnalysis!.Lines).Move);
        await Observe(controller, state, engine, E4);
        Assert.Equal(first, reviews[2]);
        Assert.Equal(2, engine.Searches.Count);
        Assert.Equal(1, overlay.ClearCount);
    }

    [Theory]
    [InlineData(PlayerColor.White, "e2e4", false)]
    [InlineData(PlayerColor.Black, "e7e5", true)]
    public async Task Missed_reply_reviews_only_the_player_and_searches_only_missing_intermediate(
        PlayerColor player, string move, bool needsIntermediate)
    {
        var controller = new AnalysisController(TestConfig() with { PlayerColor = player }, new FakeOverlay(),
            captureRegion: _ => TestFrame());
        var engine = new ReviewEngine();
        var state = new GameState(ConfigHelpers.ColorToSide(player), confirmFrames: 1);
        var reviews = new List<MoveReview?>();
        controller.ReviewChanged += reviews.Add;
        await Observe(controller, state, engine, Start);
        await Observe(controller, state, engine, MidGame);
        var result = Assert.Single(reviews)!;
        Assert.Equal(move, result.Move.Uci);
        Assert.Equal("Best", result.Grade);
        if (needsIntermediate)
            Assert.Equal(($"{E4} b KQkq - 0 1", 300, 3), Assert.Single(engine.Searches));
        else
            Assert.Empty(engine.Searches);
    }

    [Fact]
    public async Task Limited_search_skips_reply_for_root_match_and_correction_replaces_review()
    {
        var engine = new ReviewEngine { Full = (_, _) => Scored("e2e4") };
        var controller = new AnalysisController(TestConfig() with { EngineLimitStrength = true },
            new FakeOverlay(), captureRegion: _ => TestFrame());
        var state = new GameState('w', confirmFrames: 1);
        var reviews = new List<MoveReview?>();
        controller.ReviewChanged += reviews.Add;
        await Observe(controller, state, engine, Start);
        await Observe(controller, state, engine, E4);
        Assert.Single(engine.Searches);
        await Observe(controller, state, engine, D4);
        Assert.Equal(["e2e4", "d2d4"], reviews.Select(r => r!.Move.Uci));
        Assert.Equal(2, engine.Searches.Count);
    }

    [Fact]
    public async Task Failed_score_and_resync_clear_previous_review_and_resync_clears_before_search()
    {
        var engine = new ReviewEngine { Normal = fen => fen.StartsWith(D4) ? Scored("d7d5", null) : Scored("e2e4") };
        var overlay = new FakeOverlay { OnClear = () => engine.Log.Add("clear"), OnShow = () => engine.Log.Add("show") };
        var controller = NewController(overlay);
        var state = new GameState('w', confirmFrames: 1, resyncAfter: 2, trustAdoptedSide: true);
        var reviews = new List<MoveReview?>();
        controller.ReviewChanged += reviews.Add;
        await Observe(controller, state, engine, Start);
        await Observe(controller, state, engine, E4);
        await Observe(controller, state, engine, D4);
        Assert.NotNull(reviews[0]);
        Assert.Null(reviews[1]);
        const string puzzle = "4k3/8/8/8/8/8/4P3/4K3";
        await Observe(controller, state, engine, puzzle);
        await Observe(controller, state, engine, puzzle);
        Assert.Null(reviews[2]);
        Assert.Equal(["clear", "normal", "show"], engine.Log.TakeLast(3));
    }

    [Fact]
    public async Task Terminal_move_in_limited_mode_needs_only_the_root_search()
    {
        var engine = new ReviewEngine { Full = (_, _) => Scored("g6h6", 150) };
        var controller = new AnalysisController(TestConfig() with { EngineLimitStrength = true },
            new FakeOverlay(), captureRegion: _ => TestFrame());
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        var reviews = new List<MoveReview?>();
        controller.ReviewChanged += reviews.Add;
        await Observe(controller, state, engine, "7k/8/5KQ1/8/8/8/8/8");
        await Observe(controller, state, engine, "7k/6Q1/5K2/8/8/8/8/8");
        Assert.Single(engine.Searches);
        Assert.Equal("Best", Assert.Single(reviews)!.Grade);
    }

    [Fact]
    public async Task Illegal_castle_after_rights_were_lost_preserves_position_and_last_review()
    {
        var engine = new ReviewEngine { Normal = _ => Scored("h1h2") };
        var controller = NewController(new FakeOverlay());
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        var reviews = new List<MoveReview?>();
        controller.ReviewChanged += reviews.Add;
        await Observe(controller, state, engine, "4k3/8/8/8/8/8/8/4K2R");
        await Observe(controller, state, engine, "4k3/8/8/8/8/8/7R/4K3");
        await Observe(controller, state, engine, "3k4/8/8/8/8/8/7R/4K3");
        await Observe(controller, state, engine, "3k4/8/8/8/8/8/8/4K2R");
        await Observe(controller, state, engine, "4k3/8/8/8/8/8/8/4K2R");
        Assert.NotNull(reviews[^1]);
        var previousReview = reviews[^1];
        var previousFen = state.CurrentFen;
        int previousSearches = engine.Log.Count;
        Assert.Equal("-", state.CastlingRights);
        const string castled = "4k3/8/8/8/8/8/8/5RK1";
        await Observe(controller, state, engine, castled);
        Assert.Equal(1, state.DesyncCount);
        Assert.Equal(previousFen, state.CurrentFen);
        Assert.Equal(previousSearches, engine.Log.Count);
        Assert.Same(previousReview, reviews[^1]);
    }

    [Theory]
    [InlineData("fail")]
    [InlineData("error")]
    [InlineData("cancel")]
    [InlineData("success")]
    public async Task Live_review_obeys_start_restart_and_stop_without_retry(string outcome)
    {
        var clock = new ManualTimeProvider();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var redrawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var engine = new ReviewEngine
        {
            Full = (_, token) =>
            {
                entered.TrySetResult();
                if (outcome == "error")
                    throw new InvalidOperationException("review failed");
                if (outcome == "fail")
                    throw new EngineUnresponsiveException("review timeout");
                if (outcome == "cancel")
                {
                    token.WaitHandle.WaitOne(TimeSpan.FromSeconds(1));
                    token.ThrowIfCancellationRequested();
                }
                return Scored("e2e4");
            },
        };
        int frames = 0, instances = 0;
        var overlay = new FakeOverlay { OnShow = () => { if (instances == 2) redrawn.TrySetResult(); } };
        var controller = new AnalysisController(TestConfig() with { EngineLimitStrength = true }, overlay,
            engineFactory: () => { instances++; return engine; },
            visionFactory: () => new FakeVision(() =>
            {
                clock.Advance(100);
                return ConfidentResult(frames++ == 0 ? Start : E4);
            }),
            captureRegion: _ => TestFrame(), timeProvider: clock) { PollInterval = TimeSpan.FromMilliseconds(2) };
        var reviews = new List<MoveReview?>();
        controller.ReviewChanged += review =>
        {
            reviews.Add(review);
            if (review is not null)
                completed.TrySetResult();
        };
        controller.Start();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            if (outcome is "fail" or "error")
                await redrawn.Task.WaitAsync(TimeSpan.FromSeconds(2));
            if (outcome == "success")
                await completed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            await controller.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }

        Assert.Single(engine.Searches);
        Assert.Equal(outcome is "fail" or "error" ? 2 : 1, instances);
        Assert.Null(reviews[0]);
        Assert.Equal(outcome == "cancel" ? 1 : 2, reviews.Count);
        if (outcome == "success")
            Assert.Equal("Best", reviews[^1]!.Grade);
        else
            Assert.Null(reviews[^1]);
    }
}
