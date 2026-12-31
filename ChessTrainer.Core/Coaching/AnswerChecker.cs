using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Core.Coaching;

public sealed class AnswerChecker(AppConfig config, Func<IEngineClient>? factory = null) : IDisposable
{
    private readonly object _gate = new();
    private IEngineClient? _engine;
    private bool _disposed;

    public Task<Answer> CheckAsync(PracticePuzzle puzzle, string input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result = puzzle.Check(input, out var move);
        if (move is null)
            return Task.FromResult(result);

        return Task.Run(() =>
        {
            lock (_gate)
            {
                token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(_disposed, this);
                try
                {
                    _engine ??= factory?.Invoke() ?? new StockfishEngine(options:
                        EngineOptions.FromConfig(config) with { LimitStrength = false });
                    int time = Math.Min(config.EngineMoveTimeMs, 1000);
                    var before = _engine.AnalyzeFullStrength(move.FenBefore, time, 1, token);
                    token.ThrowIfCancellationRequested();
                    var after = before.Any(line => line.Move == move.Uci) || MoveReview.IsTerminal(move, out _)
                        ? [] : _engine.AnalyzeFullStrength(move.FenAfter, time, 1, token);
                    token.ThrowIfCancellationRequested();
                    var review = MoveReview.Create(move, before, after);
                    if (review is null)
                        return Answer.Unchecked;

                    // Older saved puzzles carry the missed mate only in the explanation.
                    bool mate = puzzle.ForcesMate || puzzle.San.EndsWith('#') ||
                        puzzle.Explanation.StartsWith("Missed mate in ", StringComparison.Ordinal);
                    if (review.MissedMateIn.HasValue || mate && !(before.Any(line =>
                        line.Move == move.Uci && line.MateIn > 0) || after.FirstOrDefault()?.MateIn < 0))
                        return Answer.Different;
                    return review.Grade is "Best" or "Excellent" ? Answer.Equivalent : Answer.Different;
                }
                catch (Exception)
                {
                    _engine?.Dispose();
                    _engine = null;
                    token.ThrowIfCancellationRequested();
                    return Answer.Unchecked;
                }
            }
        }, token);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _engine?.Dispose();
            _engine = null;
        }
    }
}
