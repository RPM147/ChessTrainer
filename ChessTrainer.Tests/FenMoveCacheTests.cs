using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class FenMoveCacheTests
{
    private static EngineLine Line(string move) => new(move, 10, null, 4, [move]);

    [Fact]
    public void Repeated_fen_returns_cached_moves()
    {
        var cache = new FenMoveCache(capacity: 2);
        string fen = GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq");
        EngineLine[] moves = [Line("e2e4"), Line("d2d4")];

        cache.Set(fen, moves);

        Assert.True(cache.TryGet(fen, out var cached));
        Assert.Equal(moves, cached);
    }

    [Fact]
    public void Cache_evicts_least_recently_used_fen()
    {
        var cache = new FenMoveCache(capacity: 2);
        string first = GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq");
        string second = GameLogic.BuildFen(GameLogic.StartPlacement, 'b', "KQkq");
        string third = GameLogic.BuildFen("8/8/8/8/8/8/8/4K3", 'w', "-");

        cache.Set(first, [Line("e2e4")]);
        cache.Set(second, [Line("e7e5")]);
        Assert.True(cache.TryGet(first, out _)); // first is now most recent
        cache.Set(third, [Line("e1e2")]);

        Assert.True(cache.TryGet(first, out _));
        Assert.False(cache.TryGet(second, out _));
        Assert.True(cache.TryGet(third, out _));
    }

    [Fact]
    public void Strength_settings_produce_distinct_cache_keys_for_same_fen()
    {
        string fen = GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq");
        string fullKey = $"{new EngineOptions(false, 1800).CacheKey}|{fen}";
        string limitedKey = $"{new EngineOptions(true, 1800).CacheKey}|{fen}";
        var cache = new FenMoveCache(capacity: 4);

        cache.Set(fullKey, [Line("e2e4")]);
        cache.Set(limitedKey, [Line("d2d4")]);

        Assert.True(cache.TryGet(fullKey, out var full));
        Assert.True(cache.TryGet(limitedKey, out var limited));
        Assert.Equal("e2e4", Assert.Single(full).Move);
        Assert.Equal("d2d4", Assert.Single(limited).Move);
    }

    [Fact]
    public void Cache_survives_concurrent_reads_writes_and_clears()
    {
        // FIX Phase 1.4: mixed operations from many threads must neither throw
        // nor corrupt the LRU bookkeeping.
        var cache = new FenMoveCache(capacity: 8);
        string[] fens = Enumerable.Range(0, 32).Select(i => $"fen-{i}").ToArray();

        Parallel.For(0, 4_000, i =>
        {
            string fen = fens[i % fens.Length];
            switch (i % 3)
            {
                case 0:
                    cache.Set(fen, [Line("e2e4")]);
                    break;
                case 1:
                    cache.TryGet(fen, out _);
                    break;
                default:
                    if (i % 300 == 0)
                        cache.Clear();
                    else
                        cache.Set(fen, [Line("d2d4"), Line("g1f3")]);
                    break;
            }
        });

        Assert.InRange(cache.Count, 0, 8);
    }
}
