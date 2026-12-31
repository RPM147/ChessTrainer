using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class AnalysisTextTests
{
    [Theory]
    [InlineData('w', 180, null, "+1.8", "White is better")]
    [InlineData('b', 40, null, "-0.4", "Equal")]
    [InlineData('w', -4, null, "0.0", "Equal")]
    [InlineData('b', -49, null, "+0.5", "Equal")]
    [InlineData('w', -50, null, "-0.5", "Black is slightly better")]
    [InlineData('b', -149, null, "+1.5", "White is slightly better")]
    [InlineData('b', 150, null, "-1.5", "Black is better")]
    [InlineData('w', 299, null, "+3.0", "White is better")]
    [InlineData('b', -300, null, "+3.0", "White is winning")]
    [InlineData('w', -500, null, "-5.0", "Black is winning")]
    [InlineData('w', null, 3, "#3", "White mates in 3")]
    [InlineData('b', null, 3, "#-3", "Black mates in 3")]
    [InlineData('b', null, -3, "#3", "White mates in 3")]
    [InlineData('w', null, -3, "#-3", "Black mates in 3")]
    [InlineData('b', null, 0, "#0", "White mates in 0")]
    [InlineData('w', null, null, "?", "Evaluation unavailable")]
    public void Scores_use_white_perspective(char side, int? cp, int? mate, string score, string verdict)
    {
        var line = new EngineLine("g1f3", cp, mate, 10, ["g1f3"]);
        Assert.Equal((score, verdict), AnalysisText.Evaluation(line, side));
    }

    [Theory]
    [InlineData("4k3/3p4/8/8/4P3/8/8/4K1N1 w - - 0 12", "g1f3 d7d5 e4d5", "12. Nf3 d5 13. exd5")]
    [InlineData("4k3/3p4/8/8/4P3/8/8/4K3 b - - 0 12", "d7d5 e4d5", "12... d5 13. exd5")]
    [InlineData("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1", "e1g1 e8c8", "1. O-O O-O-O")]
    [InlineData("5k2/8/8/8/8/8/8/4K2R w K - 0 1", "e1g1", "1. O-O+")]
    [InlineData("4k3/P7/8/8/8/8/8/4K3 w - - 0 1", "a7a8q", "1. a8=Q+")]
    [InlineData("4k3/8/8/8/8/8/p7/1R2K3 b - - 0 2", "a2b1n", "2... axb1=N")]
    [InlineData("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 1", "e5d6", "1. exd6")]
    [InlineData("4k3/8/8/8/8/8/8/1N2KN2 w - - 0 1", "b1d2", "1. Nbd2")]
    [InlineData("4k3/8/8/8/8/1N6/8/1N2KN2 w - - 0 1", "f1d2", "1. Nfd2")]
    [InlineData("4k3/8/8/8/8/1N6/8/1N2KN2 w - - 0 1", "b3d2", "1. N3d2")]
    [InlineData("k3r3/8/8/4N3/8/8/8/4K1N1 w - - 0 1", "g1f3", "1. Nf3")]
    [InlineData("4k3/8/8/8/8/R7/8/R3K3 w - - 0 1", "a3a2", "1. R3a2")]
    [InlineData("4k3/8/8/8/8/1N6/8/1N2KN2 w - - 0 1", "b1d2", "1. Nb1d2")]
    [InlineData(GameLogic.StartPlacement + " w KQkq - 0 1", "f2f3 e7e5 g2g4 d8h4", "1. f3 e5 2. g4 Qh4#")]
    [InlineData(GameLogic.StartPlacement + " w KQkq - 0 1", "e2e4 e7e5 g1f3 b8c6 f1b5 a7a6 b5a4 g8f6 e1g1", "1. e4 e5 2. Nf3 Nc6 3. Bb5 a6 4. Ba4 Nf6")]
    [InlineData(GameLogic.StartPlacement + " w KQkq - 0 1", "e2e4 e7e4 g1f3", "1. e4")]
    [InlineData(GameLogic.StartPlacement + " w KQkq - 0 1", "e2e5 e7e6", "e2e5 e7e6")]
    [InlineData("bad fen", "a2a4", "a2a4")]
    public void Variation_numbers_legal_SAN_and_stops_at_failure(string fen, string moves, string expected) =>
        Assert.Equal(expected, AnalysisText.Variation(fen, moves.Split(' ')).Text);

    [Fact]
    public void Explicit_study_lists_SAN_score_and_variation()
    {
        var position = new PositionAnalysis(GameLogic.StartPlacement + " w KQkq - 0 1", 'w',
            [new EngineLine("g1f3", 30, null, 10, ["g1f3", "d7d5"])]);
        Assert.Equal("1. Nf3  +0.3  1. Nf3 d5", AnalysisText.Study(position));
    }
}
