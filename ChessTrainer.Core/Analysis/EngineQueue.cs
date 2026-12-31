using ChessTrainer.Core.Engine;

namespace ChessTrainer.Core.Analysis;

/// <summary>
/// The capture loop owns scheduling and runs the returned publication actions.
/// Only one worker touches the UCI stream. While it unwinds, keep just the
/// newest request, even if a cancelled client takes a long time to exit.
/// </summary>
internal sealed class EngineQueue(IEngineClient engine, Func<IEngineClient>? factory, CancellationToken session)
    : IAsyncDisposable
{
    internal delegate Action Search(IEngineClient client, CancellationToken token);

    private volatile IEngineClient? _client = engine;
    private CancellationTokenSource? _active;
    private Search? _next;
    private bool _discardActive;

    public Task<Action>? Running { get; private set; }
    public int? ProcessId => (_client as StockfishEngine)?.ProcessId;

    public void Invalidate()
    {
        _next = null;
        if (!_discardActive)
            _active?.Cancel();
    }

    // Let the old UCI reply drain without publishing it or replacing the engine.
    public void DiscardResult()
    {
        _next = null;
        _discardActive = Running is not null;
    }

    public void Submit(Search search)
    {
        if (Running is not null)
        {
            _next = search;
            return;
        }

        session.ThrowIfCancellationRequested();
        _active = CancellationTokenSource.CreateLinkedTokenSource(session);
        var token = _active.Token;
        Running = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            if (_client is null)
            {
                try
                {
                    _client = factory!();
                }
                catch (Exception ex) when (ex is not EngineUnresponsiveException)
                {
                    // A failed launch must consume the same bounded restart
                    // budget as a failed handshake, even on an unchanged board.
                    throw new EngineUnresponsiveException($"Could not restart engine: {ex.Message}", ex);
                }
            }
            token.ThrowIfCancellationRequested();
            try
            {
                var publish = search(_client, token);
                token.ThrowIfCancellationRequested();
                return publish;
            }
            catch
            {
                // An interrupted read can leave bestmove or option resets in flight.
                // Replace the client off the capture path, never reuse that stream.
                if (factory is not null)
                {
                    _client.Dispose();
                    _client = null;
                }
                throw;
            }
        });
    }

    public async Task<bool> CompleteAsync()
    {
        using var active = _active!;
        var running = Running!;
        bool discard = _discardActive;
        Action publish;
        try
        {
            publish = await running.ConfigureAwait(false);
        }
        catch (Exception) when (discard || active.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            _discardActive = false;
            _active = null;
            Running = null;
            if (_next is { } next && !session.IsCancellationRequested)
            {
                _next = null;
                Submit(next);
            }
        }

        // Even clients that ignore cancellation cannot publish a late result.
        if (discard || active.IsCancellationRequested)
            return false;

        publish();
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        Invalidate();
        if (Running is not null)
            await CompleteAsync().ConfigureAwait(false);
        // Single-step callers supply a borrowed engine.
        if (factory is not null)
            _client?.Dispose();
    }
}
