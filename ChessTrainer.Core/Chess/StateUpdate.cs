namespace ChessTrainer.Core.Chess;

public enum StateStatus
{
    Initialized,
    Unchanged,
    Pending,
    Changed,
    Desync,
    Resync,
}

public sealed record StateUpdate(
    StateStatus Status,
    string Placement,
    char SideToMove,
    bool IsPlayerTurn,
    bool SideIsCertain,
    bool Changed,
    bool Synced,
    string Reason)
{
    public IReadOnlyList<PlayedMove> Moves { get; init; } = [];
    public bool TakenBack { get; init; }

    // Both sides moved even if one ply could not be reconstructed.
    internal bool TwoPlies { get; init; }
}

public sealed record PlayedMove(string FenBefore, string Uci, string FenAfter, char Side);
