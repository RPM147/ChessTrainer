using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Coaching;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public partial class AnalysisControllerTests
{
    private static readonly PracticePuzzle Puzzle = new(GameRecord.StandardStart, "e2e4", "e4", "Position", "", "", 30);

    [Theory]
    [InlineData(20, -10, null, null, Answer.Equivalent)]
    [InlineData(20, 5, null, null, Answer.Different)]
    [InlineData(null, -2500, 4, null, Answer.Different)]
    [InlineData(null, null, 4, -6, Answer.Equivalent)]
    [InlineData(20, null, null, null, Answer.Unchecked)]
    public async Task Coach_grades_alternatives_at_full_strength(int? cp, int? reply, int? mate, int? replyMate, Answer expected)
    {
        var engine = new ReviewEngine
        {
            Full = (fen, _) => fen == Puzzle.Fen ? new EngineLine("e2e4", cp, mate, 12, ["e2e4"])
                : new EngineLine("d7d5", reply, replyMate, 12, ["d7d5"])
        };
        int starts = 0;
        using var checker = new AnswerChecker(new AppConfig { EngineMoveTimeMs = 2500, EngineLimitStrength = true },
            () => { starts++; return engine; });
        Assert.Equal(Answer.Correct, await checker.CheckAsync(Puzzle, "e4", default));
        Assert.Equal(Answer.Illegal, await checker.CheckAsync(Puzzle, "e5", default));
        Assert.Equal(0, starts);
        Assert.Equal(expected, await checker.CheckAsync(Puzzle, "d4", default));
        Assert.Equal(expected, await checker.CheckAsync(Puzzle, "d2d4", default));
        Assert.Equal(1, starts);
        Assert.Equal(4, engine.Searches.Count);
        Assert.All(engine.Searches, s => Assert.Equal(1000, s.Time));
        Assert.All(engine.Log, call => Assert.Equal("full", call));
    }

    [Fact]
    public async Task Coach_requires_mate_even_if_a_shorter_search_misses_the_saved_forced_mate()
    {
        var engine = new ReviewEngine { Full = (_, _) => Scored("d2d4", 2000) };
        using var checker = new AnswerChecker(new AppConfig(), () => engine);
        Assert.Equal(Answer.Equivalent, await checker.CheckAsync(Puzzle, "d4", default));
        Assert.Equal(Answer.Different, await checker.CheckAsync(Puzzle with { ForcesMate = true }, "d4", default));
        Assert.Equal(Answer.Different, await checker.CheckAsync(Puzzle with { Explanation = "Missed mate in 4." }, "d4", default));
        Assert.All(engine.Searches, s => Assert.Equal(300, s.Time));
    }

    [Fact]
    public async Task Coach_cancels_late_results_and_handles_missing_or_failed_engine()
    {
        using var cancel = new CancellationTokenSource();
        int starts = 0;
        using var checker = new AnswerChecker(new AppConfig(), () => ++starts switch
        {
            1 => new ReviewEngine { Full = (_, _) => { cancel.Cancel(); return Scored("d2d4"); } },
            2 => new ReviewEngine { Full = (_, _) => throw new IOException() },
            _ => throw new FileNotFoundException()
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => checker.CheckAsync(Puzzle, "d4", cancel.Token));
        Assert.Equal(Answer.Unchecked, await checker.CheckAsync(Puzzle, "d4", default));
        Assert.Equal(Answer.Unchecked, await checker.CheckAsync(Puzzle, "d4", default));
        Assert.Equal(Answer.Correct, await checker.CheckAsync(Puzzle, "e4", default));
        Assert.Equal(3, starts);
    }
}
