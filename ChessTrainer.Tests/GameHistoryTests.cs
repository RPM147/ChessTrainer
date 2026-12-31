using ChessTrainer.Core.Chess;

namespace ChessTrainer.Tests;

public class GameHistoryTests
{
    [Theory]
    [InlineData("From Position")]
    [InlineData("fRoM pOsItIoN")]
    public void Standard_custom_variant_survives_export(string variant)
    {
        var game = Pgn.Parse($"[Variant \"{variant}\"]\n[FEN \"7k/8/5KQ1/8/8/8/8/8 w - - 0 4\"]\n4. Qf7 *");
        var copy = Pgn.Parse(Pgn.Write(game));
        Assert.Equal(game.FenAt(1), copy.FenAt(1));
        Assert.Equal(variant, copy.Tags["Variant"]);
    }

    [Theory]
    [InlineData("1. f3 e5 2. g4 Qh4# *", "0-1")]
    [InlineData("[Result \"*\"]\n1. f3 e5 2. g4 Qh4#", "0-1")]
    [InlineData("[FEN \"7k/5Q2/6K1/8/8/8/8/8 b - - 0 1\"]\n*", "1/2-1/2")]
    [InlineData("[Result \"*\"]\n1. e4 1-0", "1-0")]
    [InlineData("[Result \"0-1\"]\n1. e4 *", "0-1")]
    public void Unspecified_results_defer_to_definite_results_or_the_board(string text, string expected)
    {
        var game = Pgn.Parse(text);
        Assert.Equal(expected, game.Result);
        Assert.Equal(expected, Pgn.Parse(Pgn.Write(game)).Result);
    }

    [Fact]
    public void Main_line_ignores_nested_variations_comments_and_annotations_and_preserves_headers()
    {
        const string text = """
            [White "A \"quoted\" name"]
            [Black "Ömer"]
            [Result "1-0"]

            1.e4! {note} (1. d4 d5 (1... Nf6)) 1... e5 $4
            2. Nf3!? ; comment
            Nc6 3. Bc4 Nf6 4. 0-0 1-0
            """;
        var game = Pgn.Parse(text);
        Assert.Equal(7, game.Moves.Count);
        Assert.Equal("4. O-O", game.Moves[^1].Numbered);
        Assert.Equal("e1g1", game.Moves[^1].Move.Uci);
        Assert.Equal("1... e5", game.Moves[1].Numbered);
        Assert.Equal(GameRecord.StandardStart, game.FenAt(0));
        Assert.EndsWith(" b KQkq e3 0 1", game.FenAt(1));
        Assert.EndsWith(" b kq - 5 4", game.FenAt(7));
        Assert.Throws<ArgumentOutOfRangeException>(() => game.FenAt(8));
        string saved = Pgn.Write(game);
        Assert.DoesNotContain("[FEN ", saved);
        var copy = Pgn.Parse(saved);
        Assert.Equal("A \"quoted\" name", copy.Tags["White"]);
        Assert.Equal("Ömer", copy.Tags["Black"]);
        Assert.Equal("1-0", copy.Result);
        Assert.Equal(game.Moves.ToArray(), copy.Moves.ToArray());
    }

    [Fact]
    public void Custom_black_start_and_promotion_round_trip()
    {
        const string fen = "7k/8/8/8/8/8/5pp1/K7 b - - 0 37";
        var game = Pgn.Parse($"[SetUp \"1\"]\n[FEN \"{fen}\"]\n\n37... g1=Q+ *");
        Assert.Equal("g2g1q", game.Moves[0].Move.Uci);
        Assert.Equal("37... g1=Q+", game.Moves[0].Numbered);
        string saved = Pgn.Write(game);
        Assert.Contains("[SetUp \"1\"]", saved);
        Assert.Contains("37... g1=Q+ *", saved);
        var copy = Pgn.Parse(saved);
        Assert.Equal(fen, copy.FenAt(0));
        Assert.Equal("7k/8/8/8/8/8/5p2/K5q1 w - - 0 38", copy.FenAt(1));
    }

    [Fact]
    public void En_passant_replay_and_checkmate_result_are_derived_from_the_board()
    {
        var ep = Pgn.Parse("1. e4 a6 2. e5 d5 3. exd6 *");
        Assert.Equal("e5d6", ep.Moves[^1].Move.Uci);
        Assert.Contains("/p2P4/8/", ep.FenAt(5));
        var mate = Pgn.Parse("1. f3 e5 2. g4 Qh4#");
        Assert.Equal("0-1", mate.Result);
        Assert.EndsWith("Qh4# 0-1", Pgn.Write(mate).TrimEnd());
    }

    [Theory]
    [InlineData("")]
    [InlineData("1. e4 rubbish d5")]
    [InlineData("1. e5")]
    [InlineData("1. e4 (1. d4")]
    [InlineData("1. e4 {unfinished")]
    [InlineData("1. e4 * 1. d4 *")]
    [InlineData("[SetUp \"1\"]\n1. e4 *")]
    [InlineData("[FEN \"invalid\"]\n*")]
    [InlineData("[FEN \"4k3/8/8/8/8/8/8/4K3 w KQkq - 0 1\"]\n*")]
    [InlineData("[FEN \"4k3/8/8/8/8/8/8/4K3 w - e6 0 1\"]\n*")]
    [InlineData("[FEN \"4k3/8/8/8/8/8/8/4K3 w - e3 0 1\"]\n*")]
    [InlineData("[Result \"1-0\"]\n1. e4 0-1")]
    [InlineData("1. f3 e5 2. g4 Qh4# 1-0")]
    [InlineData("[Variant \"Atomic\"]\n1. e4 *")]
    [InlineData("[White \"A\"]\n[White \"B\"]\n1. e4 *")]
    public void Invalid_or_multi_game_input_is_rejected(string text) =>
        Assert.Throws<FormatException>(() => Pgn.Parse(text));

    [Fact]
    public void Live_history_replaces_corrections_then_rewinds_without_mutating_old_snapshots()
    {
        var history = new GameHistory();
        var state = new GameState('w', confirmFrames: 1);
        void Observe(string placement) => history.Observe(state.Observe(placement), state.CurrentFen!);
        Observe(GameLogic.StartPlacement);
        Observe(Pgn.Parse("1. e4").FenAt(1).Split(' ')[0]);
        var old = history.Games[0];
        Observe(Pgn.Parse("1. d4").FenAt(1).Split(' ')[0]);
        Assert.Equal("e4", old.Moves.Single().San);
        Assert.Equal("d4", history.Games.Single().Moves.Single().San);
        Observe(GameLogic.StartPlacement);
        Assert.Empty(history.Games.Single().Moves);
    }

    [Fact]
    public void Pgn_files_round_trip_without_silent_overwrite_or_partial_files()
    {
        string folder = Directory.CreateTempSubdirectory("ChessTrainer-Pgn-").FullName;
        try
        {
            string path = Path.Combine(folder, "örnek.pgn");
            var first = Pgn.Parse("[White \"Çağrı\"]\n1. e4 *");
            var second = Pgn.Parse("1. d4 *");
            Pgn.Save(first, path);
            Assert.Throws<IOException>(() => Pgn.Save(second, path));
            Assert.Equal("Çağrı", Pgn.Load(path).Tags["White"]);
            Assert.Single(Directory.GetFiles(folder));
            Pgn.Save(second, path, overwrite: true);
            Assert.Equal("d4", Pgn.Load(path).Moves.Single().San);
            Assert.Throws<OperationCanceledException>(() => Pgn.Load(path, new CancellationToken(true)));
            File.WriteAllText(path, new string(' ', 2_000_001));
            Assert.Throws<InvalidDataException>(() => Pgn.Load(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void First_actual_move_corrects_the_selected_turn_and_can_be_taken_back()
    {
        var history = new GameHistory();
        var state = new GameState('b', confirmFrames: 1, trustAdoptedSide: true);
        void Observe(string placement) => history.Observe(state.Observe(placement), state.CurrentFen!);
        Observe(GameLogic.StartPlacement);
        Observe(Pgn.Parse("1. e4").FenAt(1).Split(' ')[0]);
        Assert.Equal(GameRecord.StandardStart, history.Games.Single().StartFen);
        Observe(GameLogic.StartPlacement);
        Assert.Empty(history.Games.Single().Moves);
        Assert.Equal(state.CurrentFen, history.Games.Single().StartFen);
    }

    [Fact]
    public void Unreconstructable_transitions_start_new_segments_without_inventing_moves()
    {
        var history = new GameHistory();
        var state = new GameState('w', confirmFrames: 1, resyncAfter: 2, trustAdoptedSide: true);
        void Observe(string placement) => history.Observe(state.Observe(placement), state.CurrentFen!);
        Observe("7k/P5pp/8/8/r7/8/2q2PPP/R5K1");
        Observe("r6k/6pp/8/8/8/8/2q2PPP/R5K1");
        Assert.Equal(2, history.Games.Count);
        Observe(GameLogic.StartPlacement);
        Assert.Equal(2, history.Games.Count);
        Observe(GameLogic.StartPlacement);
        Assert.Equal(3, history.Games.Count);
        Assert.All(history.Games, g => Assert.Empty(g.Moves));
    }
}

public partial class AnalysisControllerTests
{
    [Fact]
    public async Task Capture_history_records_both_plies_once_and_excludes_unconfirmed_frames()
    {
        var controller = NewController(new FakeOverlay());
        var state = new GameState('w', confirmFrames: 2);
        var engine = new ReviewEngine();
        var updates = new List<GameRecord>();
        controller.GameChanged += updates.Add;
        await Observe(controller, state, engine, Start);
        await Observe(controller, state, engine, E4);
        await Observe(controller, state, engine, MidGame);
        Assert.Empty(controller.RecordedGames.Single().Moves);
        await Observe(controller, state, engine, MidGame);
        await Observe(controller, state, engine, MidGame);
        Assert.Equal(2, updates.Count);
        var record = controller.RecordedGames.Single();
        Assert.Equal(["e4", "e5"], record.Moves.Select(m => m.San));
        Assert.Equal(state.CurrentFen, record.FenAt(2));
        Assert.Contains("1. e4 e5 *", Pgn.Write(record));
    }
}
