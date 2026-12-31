using ChessTrainer.Core.Chess;

namespace ChessTrainer.Tests;

public class GameStateTests
{
    private const string AfterE4 = "rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR";
    private const string AfterE4E5 = "rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR";
    private const string Unreachable = "8/8/8/8/8/8/8/8";

    [Theory]
    [InlineData(GameLogic.StartPlacement, AfterE4, "e2e4", 'w')]
    [InlineData("4k3/8/8/8/8/8/r7/R3K3", "4k3/8/8/8/8/8/R7/4K3", "a1a2", 'w')]
    [InlineData("r3k2r/8/8/8/8/8/8/R3K2R", "r3k2r/8/8/8/8/8/8/R4RK1", "e1g1", 'w')]
    [InlineData("r3k2r/8/8/8/8/8/8/R3K2R", "2kr3r/8/8/8/8/8/8/R3K2R", "e8c8", 'b')]
    [InlineData("4k3/P7/8/8/8/8/8/4K3", "N3k3/8/8/8/8/8/8/4K3", "a7a8n", 'w')]
    [InlineData("4k3/8/8/8/8/8/p7/1R2K3", "4k3/8/8/8/8/8/8/1q2K3", "a2b1q", 'b')]
    public void Confirmed_move_has_both_tracked_FENs_and_legal_UCI(string start, string finish, string uci, char side)
    {
        var state = new GameState(side, trustAdoptedSide: true);
        Assert.Empty(state.Observe(start).Moves);
        string before = state.CurrentFen!;
        Assert.Empty(state.Observe(finish).Moves);
        var update = state.Observe(finish);
        Assert.False(update.TakenBack);
        Assert.Equal(new PlayedMove(before, uci, state.CurrentFen!, side), Assert.Single(update.Moves));
    }

    [Fact]
    public void White_from_start_initializes_as_player_turn()
    {
        var state = new GameState('w');

        var update = state.Observe(GameLogic.StartPlacement);

        Assert.Equal(StateStatus.Initialized, update.Status);
        Assert.Equal(GameLogic.StartPlacement, state.LastPlacement);
        Assert.Equal('w', state.SideToMove);
        Assert.True(update.IsPlayerTurn);
        Assert.True(update.Changed);
        Assert.True(update.Synced);
    }

    [Fact]
    public void Black_player_waits_then_gets_turn_after_white_move_is_confirmed()
    {
        var state = new GameState('b');

        var initial = state.Observe(GameLogic.StartPlacement);
        var pending = state.Observe(AfterE4);

        Assert.Equal(StateStatus.Initialized, initial.Status);
        Assert.False(initial.IsPlayerTurn);
        Assert.Equal(StateStatus.Pending, pending.Status);
        Assert.False(pending.IsPlayerTurn);
        Assert.Equal(GameLogic.StartPlacement, state.LastPlacement);

        var changed = state.Observe(AfterE4);

        Assert.Equal(StateStatus.Changed, changed.Status);
        Assert.Equal(AfterE4, state.LastPlacement);
        Assert.Equal('b', state.SideToMove);
        Assert.True(changed.IsPlayerTurn);
        Assert.True(changed.Changed);
    }

    [Fact]
    public void Stability_gate_holds_legal_change_until_confirmed()
    {
        var state = new GameState('w', confirmFrames: 2);
        state.Observe(GameLogic.StartPlacement);

        var pending = state.Observe(AfterE4);

        Assert.Equal(StateStatus.Pending, pending.Status);
        Assert.True(pending.Synced);
        Assert.False(pending.Changed);
        Assert.Equal(GameLogic.StartPlacement, state.LastPlacement);
        Assert.Equal('w', state.SideToMove);
    }

    [Fact]
    public void Confirmed_black_move_updates_side_back_to_white()
    {
        var state = new GameState('w');
        state.Observe(GameLogic.StartPlacement);
        state.Observe(AfterE4);
        state.Observe(AfterE4);

        var pending = state.Observe(AfterE4E5);
        var changed = state.Observe(AfterE4E5);

        Assert.Equal(StateStatus.Pending, pending.Status);
        Assert.Equal('b', pending.SideToMove);
        Assert.False(pending.IsPlayerTurn);
        Assert.Equal(StateStatus.Changed, changed.Status);
        Assert.Equal('w', state.SideToMove);
        Assert.True(changed.IsPlayerTurn);
        Assert.Equal(AfterE4E5, state.LastPlacement);
    }

    [Fact]
    public void Persistent_unreachable_position_resyncs_after_threshold()
    {
        var state = new GameState('b', resyncAfter: 3);
        state.Observe(GameLogic.StartPlacement);

        var first = state.Observe(Unreachable);
        Assert.Equal(StateStatus.Desync, first.Status);
        Assert.False(first.Synced);
        Assert.Equal(1, state.DesyncCount);

        var second = state.Observe(Unreachable);
        Assert.Equal(StateStatus.Desync, second.Status);
        Assert.False(second.Synced);
        Assert.Equal(2, state.DesyncCount);

        var third = state.Observe(Unreachable);
        Assert.Equal(StateStatus.Resync, third.Status);
        Assert.True(third.Synced);
        Assert.True(third.Changed);
        Assert.Empty(third.Moves);
        Assert.False(third.TakenBack);
        Assert.Equal(Unreachable, state.LastPlacement);
        Assert.Equal('b', state.SideToMove);
        Assert.True(third.IsPlayerTurn);
        Assert.Equal(0, state.DesyncCount);
    }

    [Fact]
    public void Single_frame_glitch_is_ignored_when_position_returns_to_baseline()
    {
        var state = new GameState('w');
        state.Observe(GameLogic.StartPlacement);

        var glitch = state.Observe(Unreachable);
        var recovered = state.Observe(GameLogic.StartPlacement);

        Assert.Equal(StateStatus.Desync, glitch.Status);
        Assert.False(glitch.Synced);
        Assert.Equal(StateStatus.Unchanged, recovered.Status);
        Assert.True(recovered.Synced);
        Assert.False(recovered.Changed);
        Assert.Equal(GameLogic.StartPlacement, state.LastPlacement);
        Assert.Equal('w', state.SideToMove);
        Assert.Equal(0, state.DesyncCount);
    }

    [Fact]
    public void Empty_placement_clears_pending_without_committing_candidate()
    {
        var state = new GameState('w');
        state.Observe(GameLogic.StartPlacement);
        state.Observe(AfterE4);

        var empty = state.Observe("");
        var candidateAgain = state.Observe(AfterE4);

        Assert.Equal(StateStatus.Desync, empty.Status);
        Assert.False(empty.Synced);
        Assert.Equal(GameLogic.StartPlacement, state.LastPlacement);
        Assert.Equal(StateStatus.Pending, candidateAgain.Status);
        Assert.Equal(GameLogic.StartPlacement, state.LastPlacement);
    }

    [Fact]
    public void Resync_after_is_clamped_to_at_least_two_reads()
    {
        var state = new GameState('w', resyncAfter: 1);
        state.Observe(GameLogic.StartPlacement);

        var first = state.Observe(Unreachable);
        Assert.Equal(StateStatus.Desync, first.Status);
        Assert.Equal(GameLogic.StartPlacement, state.LastPlacement);

        var second = state.Observe(Unreachable);
        Assert.Equal(StateStatus.Resync, second.Status);
        Assert.Equal(Unreachable, state.LastPlacement);
    }

    [Fact]
    public void Confirmed_double_push_exposes_en_passant_in_current_fen()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe("4k3/8/8/8/3p4/8/4P3/4K3");

        var update = state.Observe("4k3/8/8/8/3pP3/8/8/4K3");

        Assert.Equal(StateStatus.Changed, update.Status);
        Assert.Equal("e3", state.EnPassant);
        Assert.Equal("4k3/8/8/8/3pP3/8/8/4K3 b - e3 0 1", state.CurrentFen);
    }

    [Fact]
    public void En_passant_capture_is_recognized_as_legal_transition()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe("4k3/3p4/8/4P3/8/8/8/4K3");

        var push = state.Observe("4k3/8/8/3pP3/8/8/8/4K3");
        Assert.Equal(StateStatus.Changed, push.Status);
        Assert.Equal("d6", state.EnPassant);

        var capture = state.Observe("4k3/8/3P4/8/8/8/8/4K3");
        Assert.Equal(StateStatus.Changed, capture.Status);
        Assert.True(capture.Synced);
        var move = Assert.Single(capture.Moves);
        Assert.Equal("e5d6", move.Uci);
        Assert.Contains(" w - d6 ", move.FenBefore);
        Assert.Equal('b', state.SideToMove);
        Assert.Equal("-", state.EnPassant);
        Assert.Equal(0, state.HalfmoveClock);
        Assert.Equal(2, state.FullmoveNumber);
    }

    [Fact]
    public void Returning_rook_cannot_castle_after_right_was_lost()
    {
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        state.Observe("4k3/p7/8/8/8/8/8/4K2R");
        state.Observe("4k3/p7/8/8/8/8/7R/4K3");
        state.Observe("4k3/8/p7/8/8/8/7R/4K3");
        state.Observe("4k3/8/p7/8/8/8/8/4K2R");
        state.Observe("4k3/8/8/p7/8/8/8/4K2R");
        Assert.Equal("4k3/8/8/p7/8/8/8/4K2R w - - 0 3", state.CurrentFen);

        var illegal = state.Observe("4k3/8/8/p7/8/8/8/5RK1");

        Assert.Equal(StateStatus.Desync, illegal.Status);
        Assert.False(illegal.Changed);
        Assert.Equal("4k3/8/8/p7/8/8/8/4K2R w - - 0 3", state.CurrentFen);
    }

    [Fact]
    public void Castling_right_is_permanently_lost_after_rook_leaves_home_square()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPP1/RNBQKBNR");
        Assert.Equal("KQkq", state.CastlingRights);

        state.Observe("rnbqkbnr/pppppppp/8/8/8/7R/PPPPPPP1/RNBQKBN1");
        Assert.Equal("Qkq", state.CastlingRights);

        state.Observe("rnbqkbnr/1ppppppp/p7/8/8/7R/PPPPPPP1/RNBQKBN1");
        state.Observe("rnbqkbnr/1ppppppp/p7/8/8/8/PPPPPPP1/RNBQKBNR");

        // The rook is back on h1, but the kingside right is gone for good.
        Assert.Equal("Qkq", state.CastlingRights);
        Assert.Contains(" b Qkq ", state.CurrentFen);
    }

    [Fact]
    public void Halfmove_clock_counts_quiet_moves_and_resets_on_pawn_or_capture()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe(GameLogic.StartPlacement);
        Assert.Equal($"{GameLogic.StartPlacement} w KQkq - 0 1", state.CurrentFen);

        state.Observe("rnbqkbnr/pppppppp/8/8/8/5N2/PPPPPPPP/RNBQKB1R");
        Assert.Equal(1, state.HalfmoveClock);
        Assert.Equal(1, state.FullmoveNumber);

        state.Observe("rnbqkbnr/pppp1ppp/8/4p3/8/5N2/PPPPPPPP/RNBQKB1R");
        Assert.Equal(0, state.HalfmoveClock);
        Assert.Equal(2, state.FullmoveNumber);

        state.Observe("rnbqkbnr/pppp1ppp/8/4N3/8/8/PPPPPPPP/RNBQKB1R");
        Assert.Equal(0, state.HalfmoveClock);
    }

    [Fact]
    public void Start_position_initialization_is_certain_but_midgame_is_not()
    {
        var fromStart = new GameState('w');
        Assert.True(fromStart.Observe(GameLogic.StartPlacement).SideIsCertain);

        var midGame = new GameState('w');
        Assert.False(midGame.Observe(AfterE4E5).SideIsCertain);
    }

    [Fact]
    public void Trusted_initial_side_marks_any_adopted_position_certain()
    {
        var state = new GameState('w', initialSideToMove: 'b', trustAdoptedSide: true);

        var update = state.Observe(AfterE4E5);

        Assert.Equal(StateStatus.Initialized, update.Status);
        Assert.True(update.SideIsCertain);
        Assert.Equal('b', state.SideToMove);
        Assert.False(update.IsPlayerTurn);
        Assert.Equal($"{AfterE4E5} b KQkq - 0 1", state.CurrentFen);
    }

    [Fact]
    public void Resync_marks_side_uncertain_until_confirmed_transition()
    {
        var state = new GameState('b', confirmFrames: 1, resyncAfter: 2);
        state.Observe(GameLogic.StartPlacement);

        // Three plies away, so neither one nor two missed moves can explain it.
        const string threePlies = "rnbqkbnr/pppp1ppp/8/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R";
        state.Observe(threePlies);
        var resync = state.Observe(threePlies);
        Assert.Equal(StateStatus.Resync, resync.Status);
        Assert.False(resync.SideIsCertain);
        Assert.True(resync.IsPlayerTurn);

        // A confirmed legal move proves whose turn it is.
        var changed = state.Observe("r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R");
        Assert.Equal(StateStatus.Changed, changed.Status);
        Assert.True(changed.SideIsCertain);
        Assert.Equal('w', state.SideToMove);
    }

    [Fact]
    public void Hovered_piece_dropped_back_on_its_origin_restores_the_position()
    {
        var state = new GameState('w', trustAdoptedSide: true);
        const string start = "4k3/8/8/8/8/8/8/R3K3";
        const string hover = "4k3/8/8/8/R7/8/8/4K3";
        state.Observe(start);
        state.Observe(hover);
        Assert.Equal(StateStatus.Changed, state.Observe(hover).Status);
        Assert.Equal('b', state.SideToMove);

        state.Observe(start);
        var returned = state.Observe(start);
        Assert.Equal(StateStatus.Changed, returned.Status);
        Assert.True(returned.TakenBack);
        Assert.Empty(returned.Moves);
        Assert.Equal($"{start} w Q - 0 1", state.CurrentFen);
    }

    [Fact]
    public void Returned_hover_does_not_let_the_previous_mover_move_again()
    {
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        state.Observe(GameLogic.StartPlacement);
        state.Observe(AfterE4);
        state.Observe("rnbqkbnr/ppp1pppp/3p4/8/4P3/8/PPPP1PPP/RNBQKBNR");
        state.Observe(AfterE4);
        Assert.Equal('b', state.SideToMove);

        // White hovers a knight while it is still Black's turn.
        const string knightHover = "rnbqkbnr/pppppppp/8/8/4P3/5N2/PPPP1PPP/RNBQKB1R";
        Assert.Equal(StateStatus.Desync, state.Observe(knightHover).Status);
        Assert.Equal(StateStatus.Changed, state.Observe(AfterE4E5).Status);
        Assert.Equal($"{AfterE4E5} w KQkq - 0 2", state.CurrentFen);
    }

    [Fact]
    public void Hover_on_the_way_to_the_final_square_counts_as_one_move()
    {
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        state.Observe("4k3/8/8/8/8/8/8/R3K3");
        state.Observe("4k3/8/8/8/R7/8/8/4K3");
        const string landed = "4k3/R7/8/8/8/8/8/4K3";
        var corrected = state.Observe(landed);
        Assert.Equal(StateStatus.Changed, corrected.Status);
        Assert.Equal("a1a7", Assert.Single(corrected.Moves).Uci);
        Assert.False(corrected.TakenBack);
        Assert.Equal($"{landed} b - - 1 1", state.CurrentFen);
    }

    [Theory]
    [InlineData("4k3/8/8/8/8/8/8/R3K3", "w Q - 0 1")]
    [InlineData("4k3/R7/8/8/8/8/8/4K3", "b - - 1 1")]
    public void Rook_drift_keeps_the_original_snapshot_until_drop(string dropped, string fields)
    {
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        state.Observe("4k3/8/8/8/8/8/8/R3K3");
        const string hover = "4k3/8/8/8/R7/8/8/4K3";
        Assert.Equal(StateStatus.Changed, state.Observe(hover).Status);
        Assert.Equal(StateStatus.Desync, state.Observe("4k3/8/8/8/1R6/8/8/4K3").Status);
        Assert.Equal(hover, state.LastPlacement);
        Assert.Equal(StateStatus.Changed, state.Observe(dropped).Status);
        Assert.Equal($"{dropped} {fields}", state.CurrentFen);
    }

    [Fact]
    public void Bishop_hover_during_opponents_turn_does_not_hide_the_reply()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe(GameLogic.StartPlacement);
        state.Observe(AfterE4);
        const string hover = "rnbqkbnr/pppppppp/8/8/2B1P3/8/PPPP1PPP/RNBQK1NR";
        const string hoverAfterE5 = "rnbqkbnr/pppp1ppp/8/4p3/2B1P3/8/PPPP1PPP/RNBQK1NR";
        Assert.Equal(StateStatus.Desync, state.Observe(hover).Status);
        // Now the board also matches ...e5 Bc4. Dropping back must undo just Bc4.
        Assert.Equal(StateStatus.Changed, state.Observe(hoverAfterE5).Status);
        Assert.Equal(StateStatus.Changed, state.Observe(AfterE4E5).Status);
        Assert.Equal($"{AfterE4E5} w KQkq - 0 2", state.CurrentFen);
    }

    [Fact]
    public void First_move_can_override_an_incorrect_selected_turn()
    {
        var state = new GameState('w', confirmFrames: 1, initialSideToMove: 'b', trustAdoptedSide: true);
        Assert.Equal('b', state.Observe(GameLogic.StartPlacement).SideToMove);
        var changed = state.Observe(AfterE4);
        Assert.Equal(StateStatus.Changed, changed.Status);
        Assert.Equal($"{GameLogic.StartPlacement} w KQkq - 0 1", Assert.Single(changed.Moves).FenBefore);
        Assert.Equal($"{AfterE4} b KQkq - 0 1", state.CurrentFen);
    }

    [Fact]
    public void Live_confirmation_requires_both_time_and_consecutive_frames()
    {
        var clock = new ManualTimeProvider();
        var state = new GameState('w', confirmFrames: 3,
            minConfirmDuration: TimeSpan.FromMilliseconds(200), timeProvider: clock);
        state.Observe(GameLogic.StartPlacement);
        Assert.Equal(StateStatus.Pending, state.Observe(AfterE4).Status);
        clock.Advance(200);
        Assert.Equal(StateStatus.Pending, state.Observe(AfterE4).Status);
        state.Observe(GameLogic.StartPlacement);
        state.Observe(AfterE4);
        state.Observe(AfterE4);
        clock.Advance(199);
        Assert.Equal(StateStatus.Pending, state.Observe(AfterE4).Status);
        clock.Advance(1);
        Assert.Equal(StateStatus.Changed, state.Observe(AfterE4).Status);
    }

    [Fact]
    public void Resync_requires_three_frames_and_time_on_the_same_candidate()
    {
        var clock = new ManualTimeProvider();
        var state = new GameState('w', initialSideToMove: 'b', trustAdoptedSide: true,
            minResyncDuration: TimeSpan.FromMilliseconds(1500), timeProvider: clock);
        state.Observe(GameLogic.StartPlacement);
        state.Observe(Unreachable);
        clock.Advance(1500);
        Assert.Equal(StateStatus.Desync, state.Observe(Unreachable).Status);

        const string puzzle = "4k3/8/8/8/8/8/4P3/4K3";
        state.Observe(puzzle);
        state.Observe(puzzle);
        clock.Advance(1499);
        Assert.Equal(StateStatus.Desync, state.Observe(puzzle).Status);
        clock.Advance(1);
        Assert.Equal(StateStatus.Resync, state.Observe(puzzle).Status);
        Assert.True(state.SideIsCertain);
        Assert.Equal($"{puzzle} b - - 0 1", state.CurrentFen);
    }

    [Fact]
    public void Confirmed_hover_can_be_replaced_by_another_move_from_the_snapshot()
    {
        var state = new GameState('w');
        state.Observe(GameLogic.StartPlacement);
        const string hover = "rnbqkbnr/pppppppp/8/8/8/N7/PPPPPPPP/R1BQKBNR";
        const string landed = "rnbqkbnr/pppppppp/8/8/8/2N5/PPPPPPPP/R1BQKBNR";
        state.Observe(hover);
        Assert.Equal(StateStatus.Changed, state.Observe(hover).Status);
        Assert.Equal(StateStatus.Pending, state.Observe(landed).Status);
        Assert.Equal(hover, state.LastPlacement);
        Assert.Equal(StateStatus.Changed, state.Observe(landed).Status);
        Assert.Equal($"{landed} b KQkq - 1 1", state.CurrentFen);
    }

    [Fact]
    public void Correcting_a_false_rook_move_restores_castling_and_move_counters()
    {
        var state = new GameState('b', confirmFrames: 1, trustAdoptedSide: true);
        state.Observe("rn2k2r/8/8/8/8/8/8/4K3");
        state.Observe("rn2k3/7r/8/8/8/8/8/4K3");
        Assert.Equal("q", state.CastlingRights);
        const string landed = "r3k2r/8/2n5/8/8/8/8/4K3";
        Assert.Equal(StateStatus.Changed, state.Observe(landed).Status);
        Assert.Equal($"{landed} w kq - 1 2", state.CurrentFen);
    }

    [Fact]
    public void Two_ply_transition_can_be_taken_back_one_ply_at_a_time()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe(GameLogic.StartPlacement);
        var pair = state.Observe(AfterE4E5);
        Assert.True(pair.TwoPlies);
        Assert.True(state.Observe(AfterE4).TakenBack);
        Assert.Equal(pair.Moves[0].FenAfter, state.CurrentFen);
        Assert.True(state.Observe(GameLogic.StartPlacement).TakenBack);
        Assert.Equal(GameRecord.StandardStart, state.CurrentFen);
    }

    [Fact]
    public void Takebacks_after_a_corrected_drag_skip_the_hover_position()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe(GameLogic.StartPlacement);
        state.Observe(AfterE4);
        string? before = state.CurrentFen;
        const string hover = "rnbqkbnr/pppp1ppp/4p3/8/4P3/8/PPPP1PPP/RNBQKBNR";
        Assert.Equal("e7e6", Assert.Single(state.Observe(hover).Moves).Uci);
        var corrected = Assert.Single(state.Observe(AfterE4E5).Moves);
        Assert.Equal("e7e5", corrected.Uci);
        Assert.Equal(before, corrected.FenBefore);
        Assert.True(state.Observe(AfterE4).TakenBack);
        Assert.Equal(before, state.CurrentFen);
        Assert.True(state.Observe(GameLogic.StartPlacement).TakenBack);
        Assert.Equal(GameRecord.StandardStart, state.CurrentFen);
    }

    [Fact]
    public void Corrected_drag_after_a_takeback_uses_the_restored_origin()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe(GameLogic.StartPlacement);
        state.Observe(AfterE4);
        state.Observe(AfterE4E5);
        Assert.True(state.Observe(AfterE4).TakenBack);
        const string afterD4 = "rnbqkbnr/pppppppp/8/8/3P4/8/PPP1PPPP/RNBQKBNR";
        var corrected = Assert.Single(state.Observe(afterD4).Moves);
        Assert.Equal("d2d4", corrected.Uci);
        Assert.Equal(GameRecord.StandardStart, corrected.FenBefore);
        Assert.True(state.Observe(GameLogic.StartPlacement).TakenBack);
        Assert.Equal(GameRecord.StandardStart, state.CurrentFen);
    }

    [Fact]
    public void Ambiguous_promotion_capture_clears_the_previous_takeback_stack()
    {
        const string start = "7k/P5pp/8/r7/8/8/2q2PPP/R5K1";
        const string beforePromotion = "7k/P5pp/8/8/r7/8/2q2PPP/R5K1";
        const string afterCapture = "r6k/6pp/8/8/8/8/2q2PPP/R5K1";
        var state = new GameState('b', confirmFrames: 1, trustAdoptedSide: true);
        state.Observe(start);
        Assert.Equal("a5a4", Assert.Single(state.Observe(beforePromotion).Moves).Uci);
        var pair = state.Observe(afterCapture);
        Assert.True(pair.TwoPlies);
        Assert.Empty(pair.Moves);
        foreach (char piece in "QRBN")
            Assert.Equal(StateStatus.Desync, state.Observe($"{piece}6k/6pp/8/8/r7/8/2q2PPP/R5K1").Status);
        Assert.Equal(StateStatus.Desync, state.Observe(start).Status);
        Assert.Equal(afterCapture, state.LastPlacement);
    }

    [Fact]
    public void Two_plies_from_start_require_confirmation_and_keep_the_turn()
    {
        var state = new GameState('w');
        state.Observe(GameLogic.StartPlacement);
        Assert.Equal(StateStatus.Pending, state.Observe(AfterE4E5).Status);
        Assert.Equal(GameLogic.StartPlacement, state.LastPlacement);
        var pair = state.Observe(AfterE4E5);
        Assert.Equal(StateStatus.Changed, pair.Status);
        Assert.Equal(["e2e4", "e7e5"], pair.Moves.Select(move => move.Uci));
        Assert.Equal(pair.Moves[0].FenAfter, pair.Moves[1].FenBefore);
        Assert.Equal(state.CurrentFen, pair.Moves[1].FenAfter);
        Assert.Equal($"{AfterE4E5} w KQkq - 0 2", state.CurrentFen);

        // Correct the second ply from the missed intermediate position.
        const string afterE4C5 = "rnbqkbnr/pp1ppppp/8/2p5/4P3/8/PPPP1PPP/RNBQKBNR";
        state.Observe(afterE4C5);
        Assert.Equal(StateStatus.Changed, state.Observe(afterE4C5).Status);
        Assert.Equal($"{afterE4C5} w KQkq - 0 2", state.CurrentFen);
    }

    [Theory]
    [InlineData("4k3/8/8/8/3p4/8/4P3/4K3", "4k3/8/8/8/8/4p3/8/4K3", "- - 0 2")]
    [InlineData("4k3/3p4/8/4P3/8/8/8/4K3", "4k3/8/8/3pP3/8/8/8/5K2", "- d6 0 2")]
    [InlineData("4k3/8/8/8/8/8/r7/R3K3", "5k2/8/8/8/8/8/R7/4K3", "- - 1 2")]
    [InlineData("1r2k3/P7/8/8/8/8/8/4K3", "r3k3/8/8/8/8/8/8/4K3", "- - 0 2")]
    [InlineData("r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R",
        "r4rk1/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R4RK1", "- - 2 2")]
    public void Two_plies_preserve_full_fen_even_for_special_moves(string start, string end, string fields)
    {
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        state.Observe(start);
        Assert.Equal(StateStatus.Changed, state.Observe(end).Status);
        Assert.Equal($"{end} w {fields}", state.CurrentFen);
    }

    [Fact]
    public void Promotion_captured_before_it_was_seen_reports_no_moves()
    {
        const string after = "r6k/6pp/8/8/8/8/2q2PPP/R5K1";
        var state = new GameState('w', confirmFrames: 1, trustAdoptedSide: true);
        state.Observe("7k/P5pp/8/8/r7/8/2q2PPP/R5K1");
        var update = state.Observe(after);
        Assert.Equal(StateStatus.Changed, update.Status);
        Assert.True(update.TwoPlies);
        Assert.Empty(update.Moves);
        Assert.Equal($"{after} w - - 0 2", state.CurrentFen);
    }

    [Fact]
    public void Uncertain_side_does_not_attempt_two_plies()
    {
        var state = new GameState('w', confirmFrames: 1);
        state.Observe(AfterE4E5);
        const string pair = "r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R";
        Assert.Equal(StateStatus.Desync, state.Observe(pair).Status);
        Assert.Equal(StateStatus.Desync, state.Observe(pair).Status);
        Assert.Equal(StateStatus.Resync, state.Observe(pair).Status);
        Assert.False(state.SideIsCertain);
    }

    [Fact]
    public void Baseline_adoption_discards_the_old_move_snapshot()
    {
        var state = new GameState('w', confirmFrames: 1, resyncAfter: 2, trustAdoptedSide: true);
        state.Observe(GameLogic.StartPlacement);
        state.Observe(AfterE4);
        const string puzzle = "4k3/8/8/8/8/8/8/4K3";
        state.Observe(puzzle);
        Assert.Equal(StateStatus.Resync, state.Observe(puzzle).Status);
        const string afterD4 = "rnbqkbnr/pppppppp/8/8/3P4/8/PPP1PPPP/RNBQKBNR";
        Assert.Equal(StateStatus.Desync, state.Observe(afterD4).Status);
    }
}
