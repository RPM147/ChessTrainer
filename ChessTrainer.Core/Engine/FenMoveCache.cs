namespace ChessTrainer.Core.Engine;

public sealed class FenMoveCache
{
    private readonly int _capacity;
    private readonly object _sync = new();
    private readonly Dictionary<string, CacheEntry> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _lru = new();

    public FenMoveCache(int capacity = 32)
    {
        _capacity = Math.Max(1, capacity);
    }

    public int Count
    {
        get
        {
            lock (_sync)
                return _entries.Count;
        }
    }

    public bool TryGet(string fen, out IReadOnlyList<EngineLine> moves)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fen);

        lock (_sync)
        {
            if (!_entries.TryGetValue(fen, out var entry))
            {
                moves = [];
                return false;
            }

            _lru.Remove(entry.Node);
            _lru.AddFirst(entry.Node);
            moves = entry.Moves;
            return true;
        }
    }

    public void Set(string fen, IReadOnlyList<EngineLine> moves)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fen);
        ArgumentNullException.ThrowIfNull(moves);

        var snapshot = moves.ToArray();
        lock (_sync)
        {
            if (_entries.TryGetValue(fen, out var existing))
            {
                _lru.Remove(existing.Node);
                _lru.AddFirst(existing.Node);
                _entries[fen] = new CacheEntry(snapshot, existing.Node);
                return;
            }

            var node = new LinkedListNode<string>(fen);
            _lru.AddFirst(node);
            _entries[fen] = new CacheEntry(snapshot, node);

            while (_entries.Count > _capacity && _lru.Last is not null)
            {
                string evicted = _lru.Last.Value;
                _lru.RemoveLast();
                _entries.Remove(evicted);
            }
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
            _lru.Clear();
        }
    }

    private sealed record CacheEntry(IReadOnlyList<EngineLine> Moves, LinkedListNode<string> Node);
}
