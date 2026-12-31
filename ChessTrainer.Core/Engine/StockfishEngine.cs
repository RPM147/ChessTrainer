using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.Intrinsics.X86;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;

namespace ChessTrainer.Core.Engine;

/// <summary>
/// Minimal UCI driver for Stockfish. The engine path is always resolved to an
/// ABSOLUTE path before launching, because relative/forward-slash paths fail to
/// start as a Windows process (GUIDE Lesson 9).
/// All stdout reads go through a background reader with deadlines, and stderr
/// is continuously drained, so a hung or dead engine surfaces as
/// <see cref="EngineUnresponsiveException"/> instead of blocking the caller
/// forever (FIX Phase 1.1).
/// </summary>
public sealed class StockfishEngine : IEngineClient
{
    private static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(5);
    private const int SearchTimeoutPaddingMs = 5000;

    private readonly Process _process;
    private readonly Action<string>? _commandObserver;
    private readonly EngineOptions _options;
    private readonly object _lock = new();
    private readonly BlockingCollection<string> _outputLines = new();
    private readonly Task _outputReaderTask;
    internal int ProcessId { get; }

    /// <summary>The name and version the engine reports, such as "Stockfish 19".</summary>
    public string Name { get; private set; } = "";

    public StockfishEngine(string? path = null, EngineOptions? options = null)
        : this(path, options, DefaultHandshakeTimeout)
    {
    }

    internal StockfishEngine(string? path, EngineOptions? options, TimeSpan handshakeTimeout,
        Action<string>? commandObserver = null)
    {
        _commandObserver = commandObserver;
        _options = (options ?? new EngineOptions()).Normalize();
        string exe = ResolveStockfishPath(path);
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        _process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start the Stockfish process.");
        ProcessId = _process.Id;
        _outputReaderTask = Task.Run(ReadEngineOutput);
        _ = DrainStandardErrorAsync();

        try
        {
            Send("uci");
            WaitFor("uciok", handshakeTimeout);
            Send($"setoption name Threads value {_options.Threads}");
            Send($"setoption name Hash value {_options.HashMb}");
            ApplyStrengthOptions(_options);
            Send("ucinewgame");
            Send("isready");
            WaitFor("readyok", handshakeTimeout);
        }
        catch
        {
            // A failed handshake must not leak the child process.
            Dispose();
            throw;
        }
    }

    public static IReadOnlyList<string> BuildStrengthOptionCommands(EngineOptions? options)
    {
        var normalized = (options ?? new EngineOptions()).Normalize();
        if (!normalized.LimitStrength)
            return ["setoption name UCI_LimitStrength value false"];

        return
        [
            "setoption name UCI_LimitStrength value true",
            $"setoption name UCI_Elo value {normalized.Elo}",
        ];
    }

    internal static IReadOnlyList<string> StockfishCandidates(
        string? hint, bool avx2, bool avx512, int leaf7Ebx, int leaf7Ecx)
    {
        const int ifma = 1 << 21;
        const int vnni = 1 << 11;
        const int iceLake = vnni | (1 << 1) | (1 << 6) | (1 << 8) | (1 << 9) | (1 << 10)
            | (1 << 12) | (1 << 14); // VBMI, VBMI2, GFNI, VAES, VPCLMULQDQ, BITALG, VPOPCNTDQ
        const string prefix = "stockfish-windows-x86-64";
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(hint))
            candidates.Add(hint);
        // Since Stockfish 19 one build picks the best code for the CPU by itself.
        candidates.Add(Path.Combine("stockfish", prefix + "-universal.exe"));
        if (avx512 && (leaf7Ebx & ifma) != 0 && (leaf7Ecx & iceLake) == iceLake)
            candidates.Add(Path.Combine("stockfish", prefix + "-avx512icl.exe"));
        if (avx512 && (leaf7Ecx & vnni) != 0)
            candidates.Add(Path.Combine("stockfish", prefix + "-vnni512.exe"));
        if (avx2)
            candidates.Add(Path.Combine("stockfish", prefix + "-avx2.exe"));
        candidates.Add(Path.Combine("stockfish", prefix + ".exe"));
        return candidates;
    }

    public static string ResolveStockfishPath(string? hint = null)
    {
        // Runtime checks include OS support for saving the extended registers.
        bool avx512 = Avx512F.IsSupported && Avx512BW.IsSupported && Avx512DQ.IsSupported
            && Avx512CD.IsSupported && Avx512F.VL.IsSupported;
        var features = avx512 ? X86Base.CpuId(7, 0) : default;
        var candidates = StockfishCandidates(hint, Avx2.IsSupported, avx512, features.Ebx, features.Ecx);

        return FindEngine(candidates, ConfigStore.DataDir, ConfigStore.AppDir, Directory.GetCurrentDirectory());
    }

    internal static string FindEngine(IEnumerable<string> candidates, params string[] bases)
    {
        foreach (var candidate in candidates)
        {
            if (Path.IsPathRooted(candidate))
            {
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
                continue;
            }

            foreach (var baseDir in bases)
            {
                var full = Path.GetFullPath(Path.Combine(baseDir, candidate));
                if (File.Exists(full))
                    return full;
            }
        }

        throw new FileNotFoundException(
            $"No compatible Stockfish engine found. Install it in Settings, or place the executable in {Path.Combine(ConfigStore.DataDir, "stockfish")}.");
    }

    /// <summary>Returns the engine's best move in UCI notation, or null if none.</summary>
    public string? GetBestMove(string fen, int moveTimeMs = 500, CancellationToken cancellationToken = default) =>
        GetBestLine(fen, moveTimeMs, cancellationToken)?.Move;

    private EngineLine? GetBestLine(string fen, int moveTimeMs, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GameLogic.IsValidPosition(fen))
            return null;

        lock (_lock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureEngineAlive();
            int searchMs = Math.Max(1, moveTimeMs);
            Send($"position fen {fen}");
            Send($"go movetime {searchMs}");

            var candidates = new Dictionary<string, EngineLine>(StringComparer.Ordinal);
            long deadline = SearchDeadline(searchMs);
            while (true)
            {
                string line = ReadLineOrThrow(deadline, "bestmove", cancellationToken);
                if (TryParseInfo(line, out _, out var candidate))
                    candidates[candidate.Move] = candidate;

                if (line.StartsWith("bestmove ", StringComparison.Ordinal))
                    return SelectBestLine(line, candidates);
            }
        }
    }

    /// <summary>
    /// Returns the moves the app should show for the configured engine strength.
    /// Elo-limited Stockfish weakens the final bestmove, not the MultiPV info
    /// lines, so limited mode must use the final bestmove.
    /// </summary>
    public IReadOnlyList<EngineLine> GetRecommendedMoves(
        string fen, int moveTimeMs = 1000, int n = 3, CancellationToken cancellationToken = default)
    {
        if (!_options.LimitStrength)
            return GetTopMoves(fen, moveTimeMs, n, cancellationToken);

        var line = GetBestLine(fen, moveTimeMs, cancellationToken);
        return line is null ? [] : [line];
    }

    internal static EngineLine? SelectBestLine(string bestMove, IReadOnlyDictionary<string, EngineLine> candidates)
    {
        var parts = bestMove.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !IsUciMoveLike(parts[1]))
            return null;

        string move = parts[1];
        return candidates.TryGetValue(move, out var line) ? line : new EngineLine(move, null, null, 0, [move]);
    }

    /// <summary>Returns up to <paramref name="n"/> best moves ordered best-first.</summary>
    public IReadOnlyList<EngineLine> GetTopMoves(
        string fen, int moveTimeMs = 1000, int n = 3, CancellationToken cancellationToken = default) =>
        SearchMultiPv(fen, moveTimeMs, n, cancellationToken, disableLimit: false);

    public IReadOnlyList<EngineLine> AnalyzeFullStrength(
        string fen, int moveTimeMs, int n, CancellationToken cancellationToken) =>
        SearchMultiPv(fen, moveTimeMs, n, cancellationToken, disableLimit: _options.LimitStrength);

    private IReadOnlyList<EngineLine> SearchMultiPv(
        string fen, int moveTimeMs, int n, CancellationToken cancellationToken, bool disableLimit)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (n <= 0 || !GameLogic.IsValidPosition(fen))
            return [];

        n = Math.Clamp(n, 1, 256);

        lock (_lock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureEngineAlive();
            var lines = new MultiPvLines();
            if (disableLimit)
                Send("setoption name UCI_LimitStrength value false");
            Send($"setoption name MultiPV value {n}");
            Send("isready");
            WaitFor("readyok", ReadyTimeout, cancellationToken);

            bool searchCompleted = false;
            try
            {
                int searchMs = Math.Max(1, moveTimeMs);
                Send($"position fen {fen}");
                Send($"go movetime {searchMs}");

                long deadline = SearchDeadline(searchMs);
                while (true)
                {
                    string line = ReadLineOrThrow(deadline, "bestmove", cancellationToken);
                    lines.Observe(line);

                    if (line.StartsWith("bestmove", StringComparison.Ordinal))
                        break;
                }

                searchCompleted = true;
                return lines.Top(n);
            }
            finally
            {
                // A failed search means the engine is presumed hung; skip the
                // reset so more I/O cannot mask the original exception.
                if (searchCompleted)
                {
                    Send("setoption name MultiPV value 1");
                    if (disableLimit)
                        Send("setoption name UCI_LimitStrength value true");
                    Send("isready");
                    WaitFor("readyok", ReadyTimeout, cancellationToken);
                }
            }
        }
    }

    internal sealed class MultiPvLines
    {
        private readonly SortedDictionary<int, EngineLine> _byIndex = new();
        private readonly Dictionary<string, (int Order, EngineLine Line)> _byMove = new(StringComparer.Ordinal);
        private int _order;

        public void Observe(string info)
        {
            if (!TryParseInfo(info, out int index, out var line))
                return;

            _byIndex[index] = line;
            _byMove[line.Move] = (++_order, line);
        }

        public IReadOnlyList<EngineLine> Top(int count)
        {
            // Stockfish can reorder the last iteration and report only a bound
            // for one slot. Two indices then point to the same move. Fill only
            // those gaps with the most recent displaced exact lines.
            int limit = Math.Min(count, _byIndex.Count);
            var ranked = _byIndex.Values.DistinctBy(line => line.Move).Take(limit).ToList();
            if (ranked.Count == limit)
                return ranked;

            return ranked.Concat(_byMove.Values.OrderByDescending(entry => entry.Order).Select(entry => entry.Line))
                .DistinctBy(line => line.Move)
                .Take(limit)
                .ToArray();
        }
    }

    internal static bool TryParseInfo(string line, out int index,
        [NotNullWhen(true)] out EngineLine? result)
    {
        index = 1;
        result = null;
        if (!line.StartsWith("info ", StringComparison.Ordinal))
            return false;

        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int pv = Array.IndexOf(parts, "pv");
        if (pv < 0 || pv + 1 >= parts.Length || parts.Any(p => p is "lowerbound" or "upperbound" or "string"))
            return false;

        int depth = 0;
        int? cp = null, mate = null;
        for (int i = 1; i < pv; i++)
        {
            switch (parts[i])
            {
                case "depth":
                    if (!int.TryParse(parts[++i], NumberStyles.None, CultureInfo.InvariantCulture, out depth))
                        return false;
                    break;
                case "multipv":
                    if (!int.TryParse(parts[++i], NumberStyles.None, CultureInfo.InvariantCulture, out index) || index < 1)
                        return false;
                    break;
                case "score":
                    string kind = parts[++i];
                    if (i >= pv || !int.TryParse(parts[++i], NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture, out int value))
                        return false;

                    if (kind == "cp")
                        cp = value;
                    else if (kind == "mate")
                        mate = value;
                    else
                        return false;
                    break;
            }
        }

        var moves = parts[(pv + 1)..];
        if (!moves.All(IsUciMoveLike))
            return false;

        result = new EngineLine(moves[0], cp, mate, depth, moves);
        return true;
    }

    private static bool IsUciMoveLike(string move)
    {
        if (move.Length is not (4 or 5))
            return false;

        if (!IsFile(move[0]) || !IsRank(move[1]) || !IsFile(move[2]) || !IsRank(move[3]))
            return false;

        return move.Length == 4 || move[4] is 'q' or 'r' or 'b' or 'n';
    }

    private static bool IsFile(char value) => value is >= 'a' and <= 'h';

    private static bool IsRank(char value) => value is >= '1' and <= '8';

    private void Send(string command)
    {
        try
        {
            _process.StandardInput.WriteLine(command);
            _commandObserver?.Invoke(command);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            throw new EngineUnresponsiveException($"Could not send '{command}' to Stockfish.", ex);
        }
    }

    private void ApplyStrengthOptions(EngineOptions options)
    {
        foreach (string command in BuildStrengthOptionCommands(options))
            Send(command);
    }

    private void WaitFor(string token, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            string line = ReadLineOrThrow(deadline, token, cancellationToken);
            if (line.StartsWith("id name ", StringComparison.Ordinal))
                Name = line["id name ".Length..].Trim();
            if (line.StartsWith(token, StringComparison.Ordinal))
                return;
        }
    }

    private void EnsureEngineAlive()
    {
        if (_process.HasExited)
            throw new EngineUnresponsiveException("Stockfish process has exited.");
    }

    private static long SearchDeadline(int searchMs) =>
        Environment.TickCount64 + searchMs + SearchTimeoutPaddingMs;

    /// <summary>
    /// Takes the next engine line within the deadline. Throws when the deadline
    /// passes or the engine's output stream has ended (process death).
    /// </summary>
    private string ReadLineOrThrow(long deadlineTick, string expectation, CancellationToken cancellationToken)
    {
        long remainingMs = deadlineTick - Environment.TickCount64;
        if (remainingMs > 0
            && _outputLines.TryTake(out string? line, (int)Math.Min(remainingMs, int.MaxValue), cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return line;
        }

        cancellationToken.ThrowIfCancellationRequested();
        throw new EngineUnresponsiveException(
            _process.HasExited || _outputLines.IsAddingCompleted
                ? $"Stockfish exited before answering '{expectation}'."
                : $"Stockfish did not answer '{expectation}' in time.");
    }

    private void ReadEngineOutput()
    {
        try
        {
            string? line;
            while ((line = _process.StandardOutput.ReadLine()) is not null)
                _outputLines.Add(line);
        }
        catch
        {
            // Stream torn down mid-read (engine death or Dispose); same as EOF.
        }
        finally
        {
            _outputLines.CompleteAdding();
        }
    }

    private async Task DrainStandardErrorAsync()
    {
        try
        {
            // Keep the stderr pipe empty so a chatty or crashing engine can
            // never block on a full buffer.
            await _process.StandardError.ReadToEndAsync().ConfigureAwait(false);
        }
        catch
        {
            // The drain only exists to keep the pipe empty.
        }
    }

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                // A cancelled read can leave Stockfish thinking for the entire move budget.
                Send("stop");
                Send("quit");
                if (!_process.WaitForExit(500))
                    _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best-effort shutdown; ignore errors during teardown.
        }
        finally
        {
            _process.Dispose();
        }

        try
        {
            // Killing the process ends the reader via EOF; only dispose the
            // queue once the reader has actually stopped touching it.
            if (_outputReaderTask.Wait(TimeSpan.FromMilliseconds(500)))
                _outputLines.Dispose();
        }
        catch
        {
            // Reader did not stop in time; leave the queue to the GC.
        }
    }
}
