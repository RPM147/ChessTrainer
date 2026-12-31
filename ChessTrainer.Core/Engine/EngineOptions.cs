using ChessTrainer.Core.Config;

namespace ChessTrainer.Core.Engine;

public sealed record EngineOptions(
    bool LimitStrength = false,
    int Elo = AppConfig.DefaultEngineElo,
    int Threads = 0,
    int HashMb = 128)
{
    public static EngineOptions FromConfig(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new EngineOptions(config.EngineLimitStrength, config.EngineElo,
            config.EngineThreads, config.EngineHashMb).Normalize();
    }

    public EngineOptions Normalize() =>
        this with
        {
            Elo = Math.Clamp(Elo, AppConfig.MinEngineElo, AppConfig.MaxEngineElo),
            Threads = Threads <= 0
                ? Math.Clamp(Environment.ProcessorCount / 4, 1, 4)
                : Math.Min(Threads, Environment.ProcessorCount),
            HashMb = Math.Clamp(HashMb, 16, 4096),
        };

    public string CacheKey =>
        LimitStrength
            ? $"elo:{Normalize().Elo}"
            : "full-strength";
}
