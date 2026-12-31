namespace ChessTrainer.Core.Engine;

/// <summary>
/// Thrown when Stockfish stops answering: a hung search, a dead stdin/stdout
/// pipe, or a process that exited unexpectedly. The engine instance is not
/// usable afterwards; callers should dispose it and start a fresh one.
/// </summary>
public sealed class EngineUnresponsiveException : Exception
{
    public EngineUnresponsiveException(string message)
        : base(message)
    {
    }

    public EngineUnresponsiveException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
