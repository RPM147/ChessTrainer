namespace ChessTrainer.Core.Engine;

/// <summary>
/// The engine surface the analysis loop depends on. Extracted so the loop can be
/// unit-tested with a fake engine instead of a live Stockfish process
/// (FIX Phase 4.1).
/// </summary>
public interface IEngineClient : IDisposable
{
    /// <summary>Searches without the Elo limit. Dispose after cancellation or engine failure.</summary>
    IReadOnlyList<EngineLine> AnalyzeFullStrength(
        string fen, int moveTimeMs, int n, CancellationToken cancellationToken);

    /// <summary>Returns the moves to show, best-first, for the given FEN.</summary>
    /// <remarks>
    /// Cancellation can leave a search in progress. Dispose the client after
    /// cancellation. Reusing it could consume output from the cancelled search.
    /// </remarks>
    IReadOnlyList<EngineLine> GetRecommendedMoves(
        string fen, int moveTimeMs = 1000, int n = 3, CancellationToken cancellationToken = default);
}
