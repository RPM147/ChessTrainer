using System.Collections.Concurrent;
using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class HintPresenterTests
{
    private static readonly PositionAnalysis Start = new(GameLogic.StartPlacement + " w KQkq - 0 1", 'w',
        [new EngineLine("e2e4", 30, null, 12, ["e2e4", "e7e5"]), new EngineLine("d2d4", 25, null, 11, ["d2d4"])]);
    private static readonly PositionAnalysis Next = new(
        "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq - 0 1", 'b',
        [new EngineLine("e7e5", 130, null, 10, ["e7e5"])]);

    private readonly Board _board = new();
    private readonly HintPresenter _presenter;
    private HintView _view = null!;

    public HintPresenterTests()
    {
        _presenter = new HintPresenter(_board);
        _presenter.Changed += view => _view = view;
    }

    [Fact]
    public void Recognition_markers_are_independent_of_hint_progress_and_reset_with_session()
    {
        _presenter.ShowAnalysis(Start);
        _presenter.NextHint();
        _presenter.MarkUncertain(["f2", "b4"]);
        _presenter.MarkUncertain(["f2", "b4"]);
        Assert.Equal(1, _board.MarkerDraws);
        Assert.Equal(1, _view.Level);
        _presenter.Clear();
        Assert.Equal(["f2", "b4"], _board.Markers);
        _presenter.Reset(HintMode.StepByStep);
        Assert.Empty(_board.Markers);
    }

    [Fact]
    public void Step_by_step_reveals_only_the_requested_information()
    {
        _presenter.ShowAnalysis(Start);
        Assert.True(_view.Available);
        Assert.Equal(12, _view.Depth);
        AssertHidden();

        _presenter.NextHint();
        Assert.Equal((1, "e2"), (_view.Level, _board.Last));
        Assert.Equal(("+0.3", "Equal"), (_view.ScoreText, _view.Verdict));
        Assert.Null(_view.LineText);

        _presenter.NextHint();
        Assert.Equal((2, "e2 e4"), (_view.Level, _board.Last));
        Assert.Null(_view.LineText);

        _presenter.NextHint();
        Assert.Equal((3, "e2e4 d2d4"), (_view.Level, _board.Last));
        Assert.Equal("1. e4 e5", _view.LineText);
        _presenter.NextHint();
        Assert.Equal(3, _view.Level);
        _presenter.Hide();
        AssertHidden();
        _presenter.NextHint();
        _presenter.ShowAnalysis(Next);
        AssertHidden();
    }

    [Fact]
    public void Temporary_clear_suspends_hints_and_restores_the_same_level_on_redraw()
    {
        _presenter.ShowAnalysis(Start);
        _presenter.NextHint();
        _presenter.NextHint();
        _presenter.Clear();
        Assert.False(_view.Available);
        Assert.Null(_view.ScoreText);
        Assert.Null(_view.Verdict);
        Assert.Null(_view.LineText);
        var cleared = _view;
        _presenter.NextHint();
        Assert.Same(cleared, _view);
        Assert.Equal("clear", _board.Last);
        _presenter.ShowAnalysis(Start with { Lines = Start.Lines.Reverse().ToArray() });
        Assert.Equal((2, "d2 d4"), (_view.Level, _board.Last));
        _presenter.ShowAnalysis(Start);
        Assert.Equal((2, "e2 e4"), (_view.Level, _board.Last));
        _presenter.Reset(HintMode.StepByStep);
        _presenter.NextHint();
        Assert.False(_view.Available);
        _presenter.ShowAnalysis(Start);
        AssertHidden();
    }

    [Fact]
    public void Arrows_hide_keeps_score_and_survives_same_position()
    {
        _presenter.Reset(HintMode.Arrows);
        _presenter.ShowAnalysis(Start);
        Assert.Equal((3, "e2e4 d2d4"), (_view.Level, _board.Last));
        _presenter.Hide();
        _presenter.Clear();
        _presenter.ShowAnalysis(Start);
        Assert.Equal((0, "clear"), (_view.Level, _board.Last));
        Assert.Equal(("+0.3", "Equal"), (_view.ScoreText, _view.Verdict));
        Assert.Null(_view.LineText);
        _presenter.NextHint();
        Assert.Equal(1, _view.Level);
        _presenter.ShowAnalysis(Next);
        Assert.Equal((3, "-1.3", "1... e5"), (_view.Level, _view.ScoreText, _view.LineText));
    }

    [Theory]
    [InlineData(HintMode.StepByStep)]
    [InlineData(HintMode.Arrows)]
    public void Terminal_position_clears_the_board_and_ignores_hints(HintMode mode)
    {
        _presenter.Reset(mode);
        _presenter.ShowAnalysis(new PositionAnalysis("7k/6Q1/5K2/8/8/8/8/8 b - - 0 1", 'b', []));
        Assert.Equal("Checkmate", _view.Verdict);
        Assert.True(_view.NoLegalMoves);
        Assert.Equal("clear", _board.Last);
        var terminal = _view;
        _presenter.NextHint();
        Assert.Same(terminal, _view);
    }

    [Fact]
    public void Empty_results_distinguish_invalid_turn_stalemate_and_missing_analysis()
    {
        Check("4k3/8/8/8/8/8/4R3/4K3 w - - 0 1", 'w', "Invalid position", false);
        Check("7k/5Q2/5K2/8/8/8/8/8 b - - 0 1", 'b', "Stalemate", true);
        Check(Start.Fen, 'w', "Analysis unavailable", false);

        void Check(string fen, char side, string message, bool terminal)
        {
            var analysis = new PositionAnalysis(fen, side, []);
            _presenter.ShowAnalysis(analysis);
            Assert.StartsWith(message, _view.Verdict);
            Assert.Equal(_view.Verdict, AnalysisText.Study(analysis));
            Assert.Equal(terminal, _view.NoLegalMoves);
            Assert.Equal("clear", _board.Last);
        }
    }

    [Fact]
    public async Task Delayed_observer_does_not_block_newer_drawing_or_notification()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        _presenter.Changed += view =>
        {
            if (view.Level == 0)
            {
                entered.SetResult();
                release.Wait(TimeSpan.FromSeconds(1));
            }
        };
        var first = Task.Run(() => _presenter.ShowAnalysis(Start));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(1));
        var old = _view;
        try
        {
            await Task.Run(_presenter.NextHint).WaitAsync(TimeSpan.FromMilliseconds(900));
            Assert.True(old.Version < _view.Version);
            Assert.Equal("e2", _board.Last);
        }
        finally
        {
            release.Set();
            await first;
        }
    }

    [Fact]
    public void Concurrent_loop_and_UI_calls_serialize_draws_and_issue_unique_versions()
    {
        var versions = new ConcurrentBag<long>();
        _presenter.Changed += view => versions.Add(view.Version);
        Parallel.For(0, 500, i =>
        {
            switch (i % 5)
            {
                case 0: _presenter.ShowAnalysis(Start); break;
                case 1: _presenter.NextHint(); break;
                case 2: _presenter.Hide(); break;
                case 3: _presenter.Clear(); break;
                case 4: _presenter.Reset(HintMode.StepByStep); break;
            }
        });
        Assert.Equal(Enumerable.Range(1, versions.Count).Select(i => (long)i), versions.Order());
        Assert.Equal(versions.Count, _board.Count);
    }

    [Theory]
    [InlineData("a1", 0, 7)]
    [InlineData("d4", 3, 4)]
    [InlineData("d5", 3, 3)]
    [InlineData("e4", 4, 4)]
    [InlineData("e5", 4, 3)]
    [InlineData("h8", 7, 0)]
    public void Orientation_rotates_cells_across_quadrant_boundaries(string square, int col, int row)
    {
        Assert.Equal((col, row), ConfigHelpers.BoardCell(square, BoardOrientation.WhiteBottom));
        Assert.Equal((7 - col, 7 - row), ConfigHelpers.BoardCell(square, BoardOrientation.BlackBottom));
    }

    private void AssertHidden()
    {
        Assert.Equal((0, "clear"), (_view.Level, _board.Last));
        Assert.Null(_view.ScoreText);
        Assert.Null(_view.Verdict);
        Assert.Null(_view.LineText);
    }

    private sealed class Board : IBoardOverlay
    {
        public int MarkerDraws { get; private set; }
        public IReadOnlyList<string> Markers { get; private set; } = [];
        public void MarkUncertain(IReadOnlyList<string> squares)
        {
            MarkerDraws++;
            Markers = squares;
        }
        private int _drawing;
        public string? Last { get; private set; }
        public int Count { get; private set; }
        public void DrawMoves(IReadOnlyList<string> moves) => Record(string.Join(" ", moves));
        public void DrawPieceHint(string square) => Record(square);
        public void DrawAreaHint(string pieceSquare, string targetSquare) => Record($"{pieceSquare} {targetSquare}");
        public void Clear() => Record("clear");

        private void Record(string drawing)
        {
            Assert.Equal(0, Interlocked.Exchange(ref _drawing, 1));
            Last = drawing;
            Count++;
            Interlocked.Exchange(ref _drawing, 0);
        }
    }
}
