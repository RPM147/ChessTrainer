using GeraChessBoard = global::Chess.ChessBoard;

namespace ChessTrainer.Core.Chess;

public sealed class GameState
{
    private readonly char _playerSide;
    private readonly char _initialSideToMove;
    private readonly bool _trustAdoptedSide;
    private readonly bool _whiteStarts;
    private readonly int _confirmFrames;
    private readonly int _resyncAfter;

    private readonly TimeProvider _time;
    private readonly TimeSpan _minConfirmDuration;
    private readonly TimeSpan _minResyncDuration;
    private Position? _current;
    private readonly Stack<Position> _previous = new();
    private string? _pendingPlacement;
    private Transition? _pendingTransition;
    private long _pendingSince;
    private int _pendingCount;
    private int _desyncCount;

    // TurnProven: a confirmed move established the side, unlike a selected Turn.
    private sealed record Position(
        string Placement, char Side, bool Certain, string Castling, string Ep, int Halfmove, int Fullmove,
        bool TurnProven = false)
    {
        public string Fen => GameLogic.BuildFen(Placement, Side, Castling, Ep, Halfmove, Fullmove);

        public Position Advance(string placement, char nextSide)
        {
            char mover = Opposite(nextSide);
            var move = GameLogic.AnalyzeTransition(Placement, placement, mover);
            return new Position(
                placement, nextSide, true,
                GameLogic.IntersectCastling(Castling, GameLogic.DerivePositionalCastling(placement)),
                move.EnPassantTarget ?? "-",
                move.IsCapture || move.IsPawnMove ? 0 : Halfmove + 1,
                mover == 'b' ? Fullmove + 1 : Fullmove,
                TurnProven: true);
        }
    }

    // Keep the position immediately before the final ply, even after a missed reply.
    private sealed record Transition(
        Position? Before, Position After, Position? First = null, bool AmbiguousMiddle = false);

    public GameState(
        char playerSide,
        int confirmFrames = 2,
        int resyncAfter = 3,
        char? initialSideToMove = null,
        bool trustAdoptedSide = false,
        TimeSpan minConfirmDuration = default,
        TimeSpan minResyncDuration = default,
        TimeProvider? timeProvider = null,
        bool whiteStarts = false)
    {
        _playerSide = NormalizeSide(playerSide);
        _initialSideToMove = NormalizeSide(initialSideToMove ?? playerSide);
        _trustAdoptedSide = trustAdoptedSide;
        _whiteStarts = whiteStarts;
        _confirmFrames = Math.Max(1, confirmFrames);
        _resyncAfter = Math.Max(2, resyncAfter);
        _time = timeProvider ?? TimeProvider.System;
        _minConfirmDuration = minConfirmDuration;
        _minResyncDuration = minResyncDuration;
    }

    public string? LastPlacement => _current?.Placement;

    public char SideToMove => _current?.Side ?? _initialSideToMove;

    public bool SideIsCertain => _current?.Certain ?? false;

    public string CastlingRights => _current?.Castling ?? "-";

    public string EnPassant => _current?.Ep ?? "-";

    public int HalfmoveClock => _current?.Halfmove ?? 0;

    public int FullmoveNumber => _current?.Fullmove ?? 1;

    public int DesyncCount => _desyncCount;

    public string? CurrentFen => _current?.Fen;

    public StateUpdate Observe(string placement)
    {
        if (string.IsNullOrWhiteSpace(placement))
        {
            ClearPending();
            return Update(
                StateStatus.Desync,
                string.Empty,
                changed: false,
                synced: false,
                reason: "Empty placement.");
        }

        if (_current is null)
            return Initialize(placement);

        if (string.Equals(placement, _current.Placement, StringComparison.Ordinal))
        {
            ClearPending();
            _desyncCount = 0;
            return Update(
                StateStatus.Unchanged,
                placement,
                changed: false,
                synced: true,
                reason: "Placement unchanged.");
        }

        TrackPending(_current, placement);
        TimeSpan elapsed = _time.GetElapsedTime(_pendingSince);
        if (_pendingTransition is { } transition)
        {
            _desyncCount = 0;
            if (_pendingCount >= _confirmFrames && elapsed >= _minConfirmDuration)
            {
                if (transition.Before is null)
                    _previous.Pop();
                else if (transition.AmbiguousMiddle)
                    _previous.Clear();
                else if (transition.First is { } first)
                {
                    _previous.Push(first);
                    _previous.Push(transition.Before);
                }
                else if (transition.Before == _current)
                    _previous.Push(_current); // A corrected drag keeps its original position.
                _current = transition.After;
                ClearPending();
                return Update(
                    StateStatus.Changed,
                    placement,
                    changed: true,
                    synced: true,
                    reason: "Legal transition confirmed.") with
                {
                    Moves = ReconstructMoves(transition),
                    TakenBack = transition.Before is null,
                    TwoPlies = transition.First is not null,
                };
            }

            return Update(
                StateStatus.Pending,
                placement,
                changed: false,
                synced: true,
                reason: "Legal transition pending confirmation.");
        }

        _desyncCount++;
        if (_pendingCount >= _resyncAfter && elapsed >= _minResyncDuration)
        {
            AdoptBaseline(placement);
            _desyncCount = 0;
            ClearPending();
            return Update(
                StateStatus.Resync,
                placement,
                changed: true,
                synced: true,
                reason: "Persistent unreachable placement adopted as baseline.");
        }

        return Update(
            StateStatus.Desync,
            placement,
            changed: false,
            synced: false,
            reason: "Placement is not reachable from tracked state.");
    }

    private StateUpdate Initialize(string placement)
    {
        AdoptBaseline(placement);
        _desyncCount = 0;
        ClearPending();

        return Update(
            StateStatus.Initialized,
            placement,
            changed: true,
            synced: true,
            reason: "Initial placement adopted.");
    }

    private static char Opposite(char side) => side == 'w' ? 'b' : 'w';

    private Transition? FindTransition(Position current, string placement)
    {
        // A drag that hovered long enough to be confirmed and was then dropped back
        // on its origin never was a move, although the way back looks like one.
        if (_previous.TryPeek(out var origin) && placement == origin.Placement)
            return new Transition(null, origin);

        // Single-move inference still works when the selected turn was wrong, but a
        // second move in a row by the same side is first checked as a correction.
        Transition? single = GameLogic.InferSideToMove(
            current.Placement, placement, current.Ep, current.Castling) is char next
            ? new Transition(current, current.Advance(placement, next))
            : null;
        bool sameSideAgain = current.TurnProven && single?.After.Side == current.Side;
        if (single is not null && !sameSideAgain)
            return single;

        try
        {
            if (_previous.TryPeek(out var before))
            {
                // The last mover is known even if the original baseline was uncertain.
                var original = before with { Side = Opposite(current.Side) };
                if (CanReach(original, placement))
                    return new Transition(before, original.Advance(placement, current.Side));
            }

            // Further drift by the same piece must not replace the saved origin.
            return !sameSideAgain && current.Certain ? FindTwoPlies(current, placement) : null;
        }
        catch
        {
            // Invalid observations or chess-library errors must leave the baseline intact.
            return null;
        }
    }

    private static Transition? FindTwoPlies(Position current, string placement)
    {
        var changed = GameLogic.ChangedSquares(current.Placement, placement);
        if (changed.Count > 8)
            return null;

        Transition? match = null;
        foreach (var (intermediate, _) in Successors(current, changed))
        {
            var middle = current.Advance(intermediate, Opposite(current.Side));
            if (!CanReach(middle, placement))
                continue;

            var after = middle.Advance(placement, current.Side);
            if (match is not null && match.After != after)
                return null;

            // A promoted piece captured at once could have been any of four.
            match = match is null
                ? new Transition(middle, after, current)
                : match with { AmbiguousMiddle = true };
        }

        return match;
    }

    private static bool CanReach(Position position, string target)
    {
        var changed = GameLogic.ChangedSquares(position.Placement, target);
        return changed.Count is >= 2 and <= 4
            && Successors(position, changed, finalPly: true).Any(next => next.Placement == target);
    }

    private static IReadOnlyList<PlayedMove> ReconstructMoves(Transition transition)
    {
        if (transition.Before is not { } before || transition.AmbiguousMiddle)
            return [];

        var moves = new List<PlayedMove>(2);
        if (transition.First is { } first)
            MatchMove(first, before, moves);
        MatchMove(before, transition.After, moves);
        return moves;
    }

    private static void MatchMove(Position before, Position after, List<PlayedMove> moves)
    {
        // Inference can override the selected Turn. Keep the original snapshot
        // intact for takebacks, and use the actual mover for the review.
        var origin = before with { Side = Opposite(after.Side) };
        try
        {
            var changed = GameLogic.ChangedSquares(origin.Placement, after.Placement);
            foreach (var (placement, move) in Successors(origin, changed, finalPly: true))
            {
                if (placement != after.Placement)
                    continue;

                moves.Add(new PlayedMove(origin.Fen, GameLogic.Uci(move), after.Fen, origin.Side));
                return;
            }
        }
        catch
        {
            // Review metadata must never invalidate a confirmed observation.
        }
    }

    private static IEnumerable<(string Placement, global::Chess.Move Move)> Successors(
        Position position, IReadOnlyList<string> changed, bool finalPly = false)
    {
        string fen = position.Fen;
        var board = GeraChessBoard.LoadFromFen(fen);
        foreach (var move in board.Moves(allowAmbiguousCastle: false, generateSan: false))
        {
            // A reply cannot restore the mover's piece on its origin. The destination
            // may disappear again, e.g. a double push captured en passant.
            if (!changed.Contains(move.OriginalPosition.ToString())
                || (finalPly && !changed.Contains(move.NewPosition.ToString())))
                continue;

            var next = GeraChessBoard.LoadFromFen(fen);
            if (next.Move(move))
                yield return (next.ToFen().Split(' ')[0], move);
        }
    }

    private void AdoptBaseline(string placement)
    {
        _previous.Clear();
        bool certain = _trustAdoptedSide || placement == GameLogic.StartPlacement;
        _current = new Position(placement, SeedSide(placement), certain, SeedCastling(placement), "-", 0, 1);
    }

    private static string SeedCastling(string placement)
    {
        try
        {
            return GameLogic.DerivePositionalCastling(placement);
        }
        catch (FormatException)
        {
            return "-";
        }
    }

    private void TrackPending(Position current, string placement)
    {
        if (string.Equals(_pendingPlacement, placement, StringComparison.Ordinal))
        {
            _pendingCount++;
            return;
        }

        _pendingPlacement = placement;
        _pendingCount = 1;
        _pendingSince = _time.GetTimestamp();
        // Cache misses as well as successes for the entire pending run.
        _pendingTransition = FindTransition(current, placement);
    }

    internal void ClearPending()
    {
        _pendingPlacement = null;
        _pendingCount = 0;
        _pendingTransition = null;
        _pendingSince = 0;
    }

    private StateUpdate Update(
        StateStatus status,
        string placement,
        bool changed,
        bool synced,
        string reason) =>
        new(
            status,
            placement,
            SideToMove,
            IsPlayerTurn: SideToMove == _playerSide,
            SideIsCertain: SideIsCertain,
            changed,
            synced,
            reason);

    private char SeedSide(string placement)
    {
        if (_trustAdoptedSide && !_whiteStarts)
            return _initialSideToMove;

        return string.Equals(placement, GameLogic.StartPlacement, StringComparison.Ordinal)
            ? 'w'
            : _initialSideToMove;
    }

    private static char NormalizeSide(char side) =>
        char.ToLowerInvariant(side) switch
        {
            'w' => 'w',
            'b' => 'b',
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Player side must be 'w' or 'b'."),
        };
}
