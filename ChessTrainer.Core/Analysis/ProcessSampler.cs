using System.ComponentModel;
using System.Diagnostics;

namespace ChessTrainer.Core.Analysis;

public sealed record ProcessUsage(double? CpuPercent, double WorkingSetMiB);

/// <summary>Sample one process at most twice a second. A new PID needs a new CPU baseline.</summary>
internal sealed class ProcessSampler
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);
    private readonly TimeProvider _clock;
    private readonly Func<int, (TimeSpan Cpu, long Bytes)?> _read;
    private int? _pid;
    private long _timestamp;
    private TimeSpan _cpu;
    private ProcessUsage? _last;

    internal ProcessSampler(TimeProvider? clock = null, Func<int, (TimeSpan, long)?>? read = null)
    {
        _clock = clock ?? TimeProvider.System;
        _read = read ?? ReadProcess;
    }

    public ProcessUsage? Sample(int? pid)
    {
        long now = _clock.GetTimestamp();
        bool same = pid == _pid;
        var elapsed = _clock.GetElapsedTime(_timestamp, now);
        if (same && elapsed < Interval)
            return _last;

        _pid = pid;
        _timestamp = now;
        if (pid is null || _read(pid.Value) is not { } snapshot)
            return _last = null;

        double? percent = null;
        if (same && _last is not null && snapshot.Cpu >= _cpu)
        {
            double fraction = (snapshot.Cpu - _cpu).TotalSeconds / elapsed.TotalSeconds;
            percent = Math.Clamp(100 * fraction / Environment.ProcessorCount, 0, 100);
        }

        _cpu = snapshot.Cpu;
        return _last = new ProcessUsage(percent, snapshot.Bytes / (1024.0 * 1024));
    }

    private static (TimeSpan, long)? ReadProcess(int pid)
    {
        try
        {
            // Own the handle independently of Stockfish shutdown on the worker.
            using var process = Process.GetProcessById(pid);
            return (process.TotalProcessorTime, process.WorkingSet64);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }
}
