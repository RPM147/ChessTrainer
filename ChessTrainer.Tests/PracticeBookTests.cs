using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Coaching;

namespace ChessTrainer.Tests;

public class PracticeBookTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly PracticePuzzle A = new(GameRecord.StandardStart, "e2e4", "e4", "Position", "A", "1. e4", 25);
    private static readonly PracticePuzzle B = new("7k/8/5KQ1/8/8/8/8/8 w - - 0 1",
        "g6g7", "Qg7#", "Checkmate", "B", "1. Qg7#", 10);

    [Theory]
    [InlineData("K - 0 1")]
    [InlineData("- e6 0 1")]
    [InlineData("- - 1001 1")]
    [InlineData("- - 0 10001")]
    public void Saved_puzzles_require_a_valid_setup(string fields)
    {
        string path = Path.GetTempFileName();
        try
        {
            var puzzle = B with { Fen = "7k/8/5KQ1/8/8/8/8/8 w " + fields };
            var data = new { Version = 1, Cards = new[] { new PracticeCard(puzzle) } };
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(data));
            Assert.Throws<InvalidDataException>(() => new PracticeBook(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Recorded_and_imported_double_pushes_round_trip_in_practice()
    {
        var game = Pgn.Parse("1. e4 a6 2. e5 d5 3. exd6 *");
        var state = new GameState('w', confirmFrames: 1);
        var puzzles = new List<PracticePuzzle>();
        for (int i = 0; i < game.Moves.Count; i++)
        {
            var fen = game.FenAt(i);
            state.Observe(fen.Split(' ')[0]);
            var move = game.Moves[i];
            foreach (string position in new[] { fen, state.CurrentFen! })
            {
                Assert.Equal(PositionStatus.Playable, GameLogic.GetPositionStatus(position));
                puzzles.Add(A with { Fen = position, Solution = move.Move.Uci, San = move.San });
            }
        }
        Assert.EndsWith(" b KQkq e3 0 1", puzzles[2].Fen);
        Assert.EndsWith(" b KQkq - 0 1", puzzles[3].Fen);
        Assert.EndsWith(" w KQkq d6 0 3", state.CurrentFen);
        var root = Directory.CreateTempSubdirectory("ChessTrainer-coach-");
        try
        {
            var path = Path.Combine(root.FullName, "practice.json");
            new PracticeBook(path).SavePuzzles(puzzles);
            Assert.Equal(puzzles.DistinctBy(p => p.Key).Count(), new PracticeBook(path).Saved.Count);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void Spacing_increases_only_on_due_success_and_resets_on_failure()
    {
        var book = new PracticeBook();
        var due = Now;
        foreach (var days in new[] { 1, 3, 7, 14, 30, 30 })
        {
            var record = book.Record(A, true, due);
            Assert.Equal(due.AddDays(days), record.Due);
            due = record.Due;
        }
        var early = book.Record(A, true, due.AddDays(-1));
        Assert.Equal(6, early.Streak);
        Assert.Equal(due, early.Due);
        var missed = book.Record(A, false, due.AddHours(-1));
        Assert.Equal(0, missed.Streak);
        Assert.Equal(due.AddMinutes(-50), missed.Due);
        Assert.Equal(missed.Due.AddDays(1), book.Record(A, true, missed.Due).Due);
    }

    [Fact]
    public void Weak_topics_win_among_due_cards_but_never_displace_a_due_card_with_a_future_one()
    {
        var book = new PracticeBook();
        Assert.Equal(A, book.Queue([B, A], Now)[0].Puzzle);
        book.Record(B, false, Now);
        Assert.Equal(A, book.Queue([B, A], Now.AddMinutes(9))[0].Puzzle);
        Assert.Equal(B, book.Queue([B, A], Now.AddMinutes(10))[0].Puzzle);
        book.Record(A, true, Now);
        Assert.Equal(B, book.Queue([A, B], Now.AddDays(2))[0].Puzzle);
        Assert.Equal(new TopicScore("Checkmate", 0, 1), book.Topics()[0]);
        var other = A with { Solution = "d2d4", San = "d4", Loss = 3, Topic = B.Topic };
        Assert.Equal(other, book.Queue([A, other], Now.AddDays(2))[0].Puzzle);
    }

    [Fact]
    public void Only_explicitly_saved_puzzles_persist_and_reanalysis_keeps_progress()
    {
        var root = Directory.CreateTempSubdirectory("ChessTrainer-coach-");
        try
        {
            string path = Path.Combine(root.FullName, "practice.json");
            var book = new PracticeBook(path);
            book.Record(A, true, Now);
            book.Record(B, false, Now);
            Assert.False(File.Exists(path));
            var later = A with { Fen = A.Fen[..^1] + "34" };
            book.SavePuzzles([A, later]);
            book.SavePuzzles([A]);
            Assert.Single(book.Saved);
            Assert.True(book.IsSaved(later));
            var loaded = new PracticeBook(path);
            Assert.Equal(A, loaded.Saved.Single());
            Assert.Equal(new TopicScore("Position", 1, 1), loaded.Topics().Single());
            var result = loaded.Record(later, false, Now.AddDays(1));
            var again = new PracticeBook(path);
            Assert.Equal(result, again.Queue(again.Saved, Now).Single());
            Assert.Single(root.GetFiles());
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"Version\":99,\"Cards\":[]}")]
    [InlineData("{\"Version\":1,\"Cards\":[null]}")]
    public void Invalid_libraries_are_never_silently_replaced(string data)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, data);
            Assert.Throws<InvalidDataException>(() => new PracticeBook(path));
            Assert.Equal(data, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Failed_persistence_leaves_session_progress_available_without_claiming_a_save()
    {
        string file = Path.GetTempFileName();
        try
        {
            var book = new PracticeBook(Path.Combine(file, "practice.json"));
            book.Record(B, true, Now);
            Assert.ThrowsAny<IOException>(() => book.SavePuzzles([B]));
            Assert.False(book.IsSaved(B));
            Assert.Equal(1, book.Queue([B], Now).Single().Correct);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
