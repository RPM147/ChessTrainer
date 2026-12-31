using System.Diagnostics;
using ChessTrainer.Core.Calibration;
using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Debug;
using ChessTrainer.Core.Engine;
using ChessTrainer.Core.Vision;
using OpenCvSharp;
using VisionEngine = ChessTrainer.Core.Vision.Vision;

namespace ChessTrainer.Core.Analysis;

/// <summary>
/// The capture → vision → state → engine → overlay loop. Lives in Core (no
/// WPF dependency) and takes optional factory seams so the loop can be
/// unit-tested with fakes; the defaults wire up the real screen capture,
/// template vision, and Stockfish (FIX Phase 4.1).
/// </summary>
public sealed class AnalysisController
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(100);
    public const int DefaultEngineMoveTimeMs = 1000;
    public const int DefaultMultiPv = 3;
    private static readonly TimeSpan TransientOverlayHold = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DebugInterval = TimeSpan.FromMilliseconds(500);
    public const int MaxConsecutiveEngineRestarts = 3;

    private readonly object _lock = new();
    // Serialize publishing a search result with cancellation, without holding
    // the session lock across an overlay call.
    private readonly object _drawLock = new();
    private readonly Queue<(Action Notify, TaskCompletionSource Delivered)> _notifications = new();
    private bool _dispatching;
    private readonly IMoveOverlay _overlay;
    private readonly string? _stockfishPath;
    private readonly string? _templatesDir;
    private readonly Func<IEngineClient> _engineFactory;
    private readonly Func<IVisionAnalyzer> _visionFactory;
    private readonly Func<BoardRegion, Mat> _captureRegion;
    private readonly Func<(Mat Image, int Left, int Top)> _captureScreen;
    private LocatedBoard? _candidate;
    private long? _lastScan;
    private BoardOrientation? _acceptedSide;
    private BoardOrientation? _pendingSide;
    private long? _waitingForSideSince;
    private volatile bool _switchRequested;
    private volatile bool _sideUnreadable;
    private readonly FenMoveCache _moveCache = new();

    private AppConfig _config;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private readonly TimeProvider _time;
    private long? _unstableSince;
    private long? _lastQuietDebug;
    private long? _lastSample;
    private string? _lastStatus;
    private bool _redrawPending;
    private bool _starting;
    private MoveReview? _review;
    private PlayedMove? _pendingReview;
    private ProcessSampler _appUsage = new();
    private ProcessSampler _engineUsage = new();
    private TickTelemetry? _lastHint;
    private GameHistory _history;
    private readonly GameWriter _writer;

    public AnalysisController(
        AppConfig config,
        IMoveOverlay overlay,
        string? stockfishPath = null,
        string? templatesDir = null,
        Func<IEngineClient>? engineFactory = null,
        Func<IVisionAnalyzer>? visionFactory = null,
        Func<BoardRegion, Mat>? captureRegion = null,
        TimeProvider? timeProvider = null,
        Func<(Mat Image, int Left, int Top)>? captureScreen = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(overlay);

        _config = ConfigStore.Normalize(config);
        _writer = new GameWriter(GameArchive.Folder, message =>
        {
            lock (_lock)
                QueueNotificationLocked(() => GameSaveFailed?.Invoke(message));
            DispatchNotifications();
        });
        _history = new(_config.AutoSaveGames ? _writer : null);
        _time = timeProvider ?? TimeProvider.System;
        _overlay = overlay;
        _stockfishPath = stockfishPath;
        _templatesDir = templatesDir;
        _engineFactory = engineFactory
            ?? (() => new StockfishEngine(_stockfishPath, EngineOptions.FromConfig(_config)));
        _visionFactory = visionFactory ?? (() => _templatesDir is null
            ? new ProfileVision(_config) : new VisionEngine(_config, _templatesDir));
        _captureRegion = captureRegion ?? ScreenCapture.CaptureRegion;
        _captureScreen = captureScreen ?? ScreenCapture.CaptureFullScreen;
    }

    public event Action<string>? StatusChanged;

    public event Action<DebugInfo>? DebugUpdated;

    public event Action<MoveReview?>? ReviewChanged;

    public event Action<BoardRegion>? BoardRelocated;

    public event Action<BoardOrientation>? SideChanged;

    public event Action<GameRecord>? GameChanged;

    public event Action<string>? GameSaveFailed;

    public IReadOnlyList<GameRecord> RecordedGames => _history.Games;

    public TimeSpan PollInterval { get; init; } = DefaultPollInterval;

    public int? EngineMoveTimeMs { get; init; }

    public int MultiPv { get; init; } = DefaultMultiPv;

    public bool IsRunning
    {
        get
        {
            lock (_lock)
                return _cts is not null;
        }
    }

    /// <summary>The digits could not be read since this session started.</summary>
    public bool SideUnreadable => _sideUnreadable;

    public const string SideUnreadableStatus = "Board coordinates are not readable. Keeping Player, Board and Turn.";

    public bool IsStarting
    {
        get
        {
            lock (_lock)
                return _starting;
        }
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_cts is not null)
                return;

            var cts = new CancellationTokenSource();
            _cts = cts;
            _starting = true;
            ResetTransientOverlayHold();
            _lastQuietDebug = null;
            _lastSample = null;
            _lastScan = null;
            _acceptedSide = _pendingSide = null;
            _waitingForSideSince = _config.AutoDetectSide ? _time.GetTimestamp() : null;
            _switchRequested = _sideUnreadable = false;
            _candidate = null;
            _lastStatus = null;
            _redrawPending = false;
            _pendingReview = null;
            _lastHint = null;
            _history = new(_config.AutoSaveGames ? _writer : null);
            _appUsage = new();
            _engineUsage = new();
            _moveCache.Clear();
            QueueReviewLocked(null);
            _loopTask = RunAsync(cts, QueueStatusLocked("Starting"));
        }

        DispatchNotifications();
    }

    public void SwitchSide()
    {
        lock (_lock)
        {
            if (_cts is { IsCancellationRequested: false })
                _switchRequested = !_switchRequested;
        }
    }

    private bool TakeSideSwitch()
    {
        if (!_switchRequested)
            return false;
        lock (_lock)
        {
            bool requested = _switchRequested;
            _switchRequested = false;
            return requested;
        }
    }

    public void Stop() => _ = StopAsync();

    public async Task StopAsync()
    {
        Task? loop = RequestStop(clearWhenIdle: false);
        if (loop is not null)
            await loop.ConfigureAwait(false);
        else
            await _writer.FlushAsync().ConfigureAwait(false);
    }

    public void Shutdown()
    {
        Shutdown(TimeSpan.FromSeconds(5));
        _writer.FlushAsync().GetAwaiter().GetResult();
    }

    internal void Shutdown(TimeSpan timeout)
    {
        Task? loop = RequestStop(clearWhenIdle: true);
        if (loop is null)
            return;

        // On timeout the loop still owns the session and will detach on exit.
        loop.Wait(timeout);
    }

    private Task? RequestStop(bool clearWhenIdle)
    {
        Task? loop;
        lock (_drawLock)
        {
            lock (_lock)
            {
                loop = _loopTask;
                if (_cts is { } owner)
                {
                    if (owner.IsCancellationRequested)
                        return loop;

                    QueueStatusLocked("Stopping");
                    // Only interrupt blocking reads and the asynchronous poll delay.
                    // No controller callback is registered with this token.
                    owner.Cancel();
                }
                else if (!clearWhenIdle)
                {
                    return null;
                }
            }

            _overlay.Clear();
            _overlay.MarkUncertain([]);
        }

        if (loop is not null)
            DispatchNotifications();
        return loop;
    }

    public void ReloadConfig(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (_lock)
        {
            if (_cts is not null)
                throw new InvalidOperationException("Stop the analysis before reloading configuration.");

            _config = ConfigStore.Normalize(config);
        }
    }

    private GameState CreateState() => new(
        ConfigHelpers.ColorToSide(_config.PlayerColor),
        initialSideToMove: ConfigHelpers.ColorToSide(_config.InitialSideToMove),
        trustAdoptedSide: true,
        confirmFrames: 3,
        resyncAfter: 3,
        minConfirmDuration: TimeSpan.FromMilliseconds(200),
        minResyncDuration: TimeSpan.FromMilliseconds(1500),
        timeProvider: _time,
        whiteStarts: _config.AutoDetectSide);

    private async Task RunAsync(CancellationTokenSource owner, Task starting)
    {
        var cancellationToken = owner.Token;
        IVisionAnalyzer? vision = null;
        try
        {
            // The asynchronously completed notification also starts the worker off the UI thread.
            await starting.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            vision = _visionFactory();
            cancellationToken.ThrowIfCancellationRequested();
            await using var searches = new EngineQueue(_engineFactory(), _engineFactory, cancellationToken);
            var state = CreateState();

            lock (_lock)
                _starting = false;
            RaiseStatus("Running");
            int consecutiveEngineRestarts = 0;
            while (!cancellationToken.IsCancellationRequested)
            {
                CaptureTick(ref vision, searches, ref state, cancellationToken);
                var poll = Task.Delay(PollInterval, _time, cancellationToken);
                // Publish a finished hint immediately, without moving the next capture deadline.
                while (_pendingSide is null && searches.Running is { } running &&
                    await Task.WhenAny(running, poll).ConfigureAwait(false) == running && !_switchRequested)
                {
                    try
                    {
                        // Only a successful analysis resets the budget. A reconnect
                        // requests a redraw and an invalidated search publishes nothing.
                        if (await searches.CompleteAsync().ConfigureAwait(false) && !_redrawPending)
                            consecutiveEngineRestarts = 0;
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        ClearFailedReview(cancellationToken);
                        if (++consecutiveEngineRestarts > MaxConsecutiveEngineRestarts)
                            throw;

                        _overlay.Clear();
                        RaiseDebug(DebugInfo.Error("EngineRestart", ex.Message));
                        string reason = ex is EngineUnresponsiveException ? "Engine unresponsive" : "Engine error";
                        RaiseStatus(
                            $"{reason}; restarting ({consecutiveEngineRestarts}/{MaxConsecutiveEngineRestarts}): {ex.Message}");
                        searches.Submit((_, _) => () =>
                        {
                            _redrawPending = true;
                            RaiseStatus("Engine restarted");
                        });
                    }
                }

                await poll.ConfigureAwait(false);
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _overlay.Clear();
            RaiseStatus($"Stopped: {ex.Message}");
            RaiseDebug(DebugInfo.Error("Fatal", ex.Message));
        }
        finally
        {
            using (owner)
            {
                try
                {
                    vision?.Dispose();
                    lock (_drawLock)
                    {
                        _overlay.Clear();
                        _overlay.MarkUncertain([]);
                    }
                }
                finally
                {
                    await _writer.FlushAsync().ConfigureAwait(false);
                    await MarkStopped(owner).ConfigureAwait(false);
                }
            }
        }
    }

    internal async Task TickAsync(
        IVisionAnalyzer vision,
        IEngineClient engine,
        GameState state,
        CancellationToken cancellationToken)
    {
        await using var searches = new EngineQueue(engine, null, cancellationToken);
        CaptureTick(ref vision, searches, ref state, cancellationToken);
        while (searches.Running is not null)
            await searches.CompleteAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    public static string SideStatus(BoardOrientation orientation, bool detected) =>
        $"{(detected ? "Side detected" : "Side")}: {orientation.BottomColor()} at the bottom.";

    private BoardOrientation? ReadSide(Mat? board)
    {
        var reading = board is null ? null : BoardOrientationReader.Read(board);
        if (reading is not null)
        {
            _waitingForSideSince = null;
            _sideUnreadable = false;
        }
        else if (_waitingForSideSince is long since && _time.GetElapsedTime(since) >= TimeSpan.FromSeconds(3))
        {
            _waitingForSideSince = null;
            _sideUnreadable = true;
            RaiseStatus(SideUnreadableStatus);
        }

        // A manual switch must not change which digits we last accepted.
        if (reading is null || reading == _acceptedSide)
        {
            _pendingSide = null;
            return null;
        }
        if (reading != _pendingSide)
        {
            _pendingSide = reading;
            return null;
        }

        _pendingSide = null;
        _acceptedSide = reading;
        return reading;
    }

    private void ChangeSide(BoardOrientation orientation, bool manual, ref IVisionAnalyzer vision,
        EngineQueue searches, ref GameState state, CancellationToken token)
    {
        var next = _config.WithBottomSide(orientation);
        if (next == _config)
            return;

        token.ThrowIfCancellationRequested();
        searches.DiscardResult();
        _config = next;
        // Single-step callers own their analyzer. A live session owns the entire profile set.
        if (IsRunning)
        {
            var previous = vision;
            vision = _visionFactory();
            if (!ReferenceEquals(previous, vision))
                previous.Dispose();
        }
        state = CreateState();
        _candidate = null;
        ResetTransientOverlayHold();
        _redrawPending = false;
        _lastHint = null;
        _pendingReview = null;
        _overlay.Reset(_config.HintMode);
        lock (_lock)
        {
            token.ThrowIfCancellationRequested();
            QueueReviewLocked(null);
            QueueNotificationLocked(() => SideChanged?.Invoke(orientation));
            QueueStatusLocked(SideStatus(orientation, !manual));
        }
        DispatchNotifications();
    }

    private void CaptureTick(
        ref IVisionAnalyzer vision,
        EngineQueue searches,
        ref GameState state,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var appUsage = _appUsage.Sample(Environment.ProcessId);
        var engineUsage = _engineUsage.Sample(searches.ProcessId);
        var totalWatch = Stopwatch.StartNew();
        double captureMs;
        double visionMs = 0;
        double stateMs = 0;
        string overlayAction;
        int? classified = null;

        var captureWatch = Stopwatch.StartNew();
        using var boardImage = BoardRelocator.Capture(_config, _captureRegion);
        captureMs = captureWatch.Elapsed.TotalMilliseconds;

        TickTelemetry Snapshot(string action) =>
            new(totalWatch.Elapsed.TotalMilliseconds, captureMs, visionMs, stateMs,
                _lastHint?.EngineMs ?? 0, _lastHint?.EngineCacheHit ?? false, action)
            {
                ClassifiedSquares = classified,
                AnalysisMs = _lastHint?.AnalysisMs,
                AppUsage = appUsage,
                EngineUsage = engineUsage
            };

        var detected = _config.AutoDetectSide ? ReadSide(boardImage) : null;
        if (_pendingSide is not null)
            return;
        bool manual = TakeSideSwitch();
        if (manual)
            detected = _config.BoardOrientation.Opposite();
        if (detected is { } orientation)
            ChangeSide(orientation, manual, ref vision, searches, ref state, cancellationToken);

        string? previousPlacement = state.LastPlacement;
        string? previousFen = state.CurrentFen;
        VisionResult? result = null;
        StateUpdate? update = null;
        IReadOnlyList<string> changedSquares = [];

        try
        {
            if (boardImage is null)
            {
                state.ClearPending();
                _overlay.MarkUncertain([]);
                if (HoldOverlayThroughTransientFrame(searches) || !TryRelocate(vision, state, searches, cancellationToken))
                    RaiseStatus("Cannot capture the board. Checking its location.");
                return;
            }

            var visionWatch = Stopwatch.StartNew();
            result = vision.ImageToResult(boardImage, state.SideToMove, _config.BoardOrientation);
            cancellationToken.ThrowIfCancellationRequested();
            visionMs = visionWatch.Elapsed.TotalMilliseconds;
            classified = vision.LastClassifiedSquares;
            changedSquares = ChangedSquaresOrEmpty(previousPlacement, result.Placement);
            lock (_drawLock)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _overlay.MarkUncertain(result.LowConfidenceSquares);
            }

            if (!VisionEngine.ResultIsConfident(
                result,
                _config.VisionMinConfidence,
                _config.VisionMaxLowConfidenceSquares))
            {
                state.ClearPending();
                bool holdingOverlay = HoldOverlayThroughTransientFrame(searches);
                if (!holdingOverlay && _config.AutoLocateBoard && TryRelocate(vision, state, searches, cancellationToken))
                    return;
                overlayAction = holdingOverlay ? "Held" : "Cleared";
                string? samplePath = SaveDebugSampleIfEnabled(boardImage, result, null, changedSquares, "low-confidence");
                RaiseDebug(CreateDebugInfo(
                    "LowConfidence",
                    result,
                    null,
                    changedSquares,
                    state,
                    samplePath,
                    Snapshot(overlayAction)));
                RaiseStatus(holdingOverlay
                    ? "Low confidence frame skipped; holding last hints"
                    : VisionEngine.ResultSuggestsOtherPieceSet(result)
                        ? VisionEngine.OtherPieceSetMessage
                        : "Low confidence persisted; overlay cleared");
                return;
            }

            var stateWatch = Stopwatch.StartNew();
            update = state.Observe(result.Placement);
            if (update.Synced)
                _candidate = null;
            stateMs = stateWatch.Elapsed.TotalMilliseconds;
            bool redrawRequested = _redrawPending && update.Status == StateStatus.Unchanged;
            if (update.Status is StateStatus.Unchanged or StateStatus.Pending && !redrawRequested)
            {
                ResetTransientOverlayHold();
                bool busy = searches.Running is not null;
                overlayAction = busy ? "Analyzing" : "NoChange";
                if (busy)
                    _lastQuietDebug ??= _time.GetTimestamp();
                if (IntervalPassed(ref _lastQuietDebug))
                {
                    RaiseDebug(CreateDebugInfo(
                        update.Status.ToString(),
                        result,
                        update,
                        changedSquares,
                        state,
                        samplePath: null,
                        Snapshot(overlayAction)));
                }
                if (!busy)
                    RaiseStatus(update.Reason);
                return;
            }

            if (!update.Synced)
            {
                bool holdingOverlay = HoldOverlayThroughTransientFrame(searches);
                // A shift by exactly one file can still produce a confident but
                // unreachable placement. Look for the tracked board before resync.
                if (_config.AutoLocateBoard && _unstableSince is long since &&
                    _time.GetElapsedTime(since) >= TimeSpan.FromMilliseconds(500)
                    && TryRelocate(vision, state, searches, cancellationToken))
                    return;
                overlayAction = holdingOverlay ? "Held" : "Cleared";
                string? samplePath = SaveDebugSampleIfEnabled(boardImage, result, update, changedSquares, "desync");
                RaiseDebug(CreateDebugInfo(
                    update.Status.ToString(),
                    result,
                    update,
                    changedSquares,
                    state,
                    samplePath,
                    Snapshot(overlayAction)));
                RaiseStatus(holdingOverlay
                    ? update.Reason + " Holding last hints."
                    : update.Reason + " Overlay cleared after repeated unstable frames.");
                return;
            }

            ResetTransientOverlayHold();
            _redrawPending = false;
            searches.Invalidate();
            _lastHint = null;
            if (state.CurrentFen is { } fen && _history.Observe(update, fen))
            {
                var game = _history.Games[^1];
                lock (_lock)
                    QueueNotificationLocked(() => GameChanged?.Invoke(game));
                DispatchNotifications();
            }
            var info = CreateDebugInfo(update.Status.ToString(), result, update, changedSquares,
                state, null, Snapshot("Analyzing"));
            SchedulePosition(searches, info, update, previousFen, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            searches.Invalidate();
            _redrawPending = true;
            ClearFailedReview(cancellationToken);
            _overlay.Clear();
            string? samplePath = result is null || boardImage is null
                ? null
                : SaveDebugSampleIfEnabled(boardImage, result, update, changedSquares, "runtime-error");
            RaiseDebug(DebugInfo.Error("Error", ex.Message, samplePath));
            RaiseStatus($"Error: {ex.Message}");
        }
    }

    private void SchedulePosition(EngineQueue searches, DebugInfo info, StateUpdate update,
        string? previousFen, CancellationToken token)
    {
        long confirmed = _time.GetTimestamp();
        char player = ConfigHelpers.ColorToSide(_config.PlayerColor);
        if (update.Status == StateStatus.Resync)
        {
            _pendingReview = null;
            PublishReview(null, token);
        }
        else if (update.TakenBack)
        {
            if (_pendingReview?.FenAfter == previousFen)
                _pendingReview = null;
            if (_review is { } last && last.Move.FenAfter == previousFen)
                PublishReview(last with { TakenBack = true }, token);
        }
        else if (update.Status == StateStatus.Changed && (update.TwoPlies || update.SideToMove != player))
        {
            _pendingReview = update.Moves.FirstOrDefault(m => m.Side == player);
            if (_pendingReview is null)
                PublishReview(null, token);
        }

        if (!update.SideIsCertain || info.Fen is not { } fen)
        {
            _overlay.Clear();
            RaiseDebug(info with { Telemetry = info.Telemetry! with { OverlayAction = "Cleared" } });
            RaiseStatus(update.Reason + " Waiting for a confirmed move before analysis.");
            return;
        }

        // Only immutable snapshots cross to the worker. Never read the mutable
        // GameState or retain the captured Mat while waiting for Stockfish.
        string key = BuildEngineCacheKey(fen);
        if (_moveCache.TryGet(key, out var cached))
        {
            Show(cached, 0, true);
            return;
        }

        if (update.Status is StateStatus.Changed or StateStatus.Resync)
            _overlay.Clear();

        int budget = EngineMoveTimeMs ?? _config.EngineMoveTimeMs;
        searches.Submit((engine, searchToken) =>
        {
            var watch = Stopwatch.StartNew();
            var moves = GameLogic.GetPositionStatus(fen) == PositionStatus.Playable
                ? engine.GetRecommendedMoves(fen, budget, MultiPv, searchToken)
                : [];
            double elapsed = watch.Elapsed.TotalMilliseconds;
            return () => Show(moves, elapsed, false);
        });

        void Show(IReadOnlyList<EngineLine> moves, double elapsed, bool cachedResult)
        {
            lock (_drawLock)
            {
                token.ThrowIfCancellationRequested();
                if (!cachedResult)
                    _moveCache.Set(key, moves);
                _overlay.ShowAnalysis(new PositionAnalysis(fen, update.SideToMove, moves));
            }

            _lastHint = info.Telemetry! with
            {
                AnalysisMs = _time.GetElapsedTime(confirmed).TotalMilliseconds,
                AppUsage = _appUsage.Sample(Environment.ProcessId),
                EngineUsage = _engineUsage.Sample(searches.ProcessId),
                EngineMs = elapsed,
                EngineCacheHit = cachedResult,
                OverlayAction = moves.Count == 0 ? "Cleared" : cachedResult ? "ReadyFromCache" : "Ready"
            };
            _lastQuietDebug = null;
            RaiseDebug(info with { Telemetry = _lastHint });
            RaiseStatus(update.Reason);

            // A fast reply supersedes the suggestions, but the player's move
            // remains eligible for grading after the newest hints are shown.
            if (_pendingReview is { } move)
                searches.Submit((engine, searchToken) => ReviewMove(engine, move, searchToken, token));
        }
    }

    private void ClearFailedReview(CancellationToken token)
    {
        if (_pendingReview is null)
            return;
        _pendingReview = null;
        PublishReview(null, token);
    }

    private bool TryRelocate(IVisionAnalyzer vision, GameState state, EngineQueue searches, CancellationToken token)
    {
        TimeSpan elapsed = _lastScan is long last ? _time.GetElapsedTime(last) : TimeSpan.MaxValue;
        if (_candidate is null)
        {
            if (elapsed < TimeSpan.FromSeconds(3))
                return false;
            _lastScan = _time.GetTimestamp();
            _candidate = BoardRelocator.Find(_config, vision, state.SideToMove, _captureScreen, state, token);
            if (_candidate is not null)
                state.ClearPending();
            return false;
        }

        if (elapsed < TimeSpan.FromMilliseconds(200))
            return false;
        var candidate = _candidate;
        _candidate = null;
        if (BoardRelocator.Confirm(candidate, _config, vision, state.SideToMove, _captureRegion) is null)
            return false;

        lock (_drawLock)
        {
            token.ThrowIfCancellationRequested();
            searches.Invalidate();
            _config = _config with { BoardRegion = candidate.Region };
            state.ClearPending();
            _overlay.Clear();
            _overlay.MarkUncertain([]);
            _redrawPending = true;
            ResetTransientOverlayHold();
        }
        BoardRelocated?.Invoke(candidate.Region);
        RaiseStatus("Board relocated. Verifying position.");
        // The next normal tick applies all state gates and redraws even an unchanged FEN.
        return true;
    }

    private bool HoldOverlayThroughTransientFrame(EngineQueue searches)
    {
        long now = _time.GetTimestamp();
        _unstableSince ??= now;
        if (_time.GetElapsedTime(_unstableSince.Value, now) < TransientOverlayHold)
            return true;

        searches.Invalidate();
        _overlay.Clear();
        _redrawPending = true;
        return false;
    }

    private void ResetTransientOverlayHold() => _unstableSince = null;

    private bool IntervalPassed(ref long? last)
    {
        long now = _time.GetTimestamp();
        if (last.HasValue && _time.GetElapsedTime(last.Value, now) < DebugInterval)
            return false;

        last = now;
        return true;
    }

    private string? SaveDebugSampleIfEnabled(
        Mat boardImage,
        VisionResult result,
        StateUpdate? update,
        IReadOnlyList<string> changedSquares,
        string status)
    {
        if (!_config.DebugSaveFailedScreenshots || !IntervalPassed(ref _lastSample))
            return null;

        var metadata = new DebugSampleMetadata(
            changedSquares,
            update?.SideToMove,
            update?.Status.ToString(),
            update?.Synced,
            update?.Reason,
            result.ProfileName is null ? null : new Dictionary<string, string?> { ["PieceProfile"] = result.ProfileName });

        return DebugSampleWriter.Save(boardImage, result, _config, status, metadata);
    }

    private static DebugInfo CreateDebugInfo(
        string status,
        VisionResult result,
        StateUpdate? update,
        IReadOnlyList<string> changedSquares,
        GameState state,
        string? samplePath,
        TickTelemetry telemetry) =>
        new(
            status,
            // Keep the last confirmed FEN separate from the raw observed placement.
            state.CurrentFen,
            result.Placement,
            result.Confidence,
            result.LowConfidenceSquares,
            changedSquares,
            state.LastPlacement is null ? '?' : state.SideToMove,
            update?.Synced ?? false,
            state.DesyncCount,
            samplePath,
            telemetry) { ProfileName = result.ProfileName };

    private static IReadOnlyList<string> ChangedSquaresOrEmpty(string? previousPlacement, string currentPlacement)
    {
        if (string.IsNullOrWhiteSpace(previousPlacement) || previousPlacement == currentPlacement)
            return [];

        try
        {
            return GameLogic.ChangedSquares(previousPlacement, currentPlacement);
        }
        catch
        {
            return [];
        }
    }

    private string BuildEngineCacheKey(string fen, bool fullStrength = false)
    {
        var options = EngineOptions.FromConfig(_config);
        if (fullStrength)
            options = options with { LimitStrength = false };
        return $"{options.CacheKey}|{fen}";
    }

    private Action ReviewMove(IEngineClient engine, PlayedMove move, CancellationToken token, CancellationToken session)
    {
        var additions = new List<(string Key, IReadOnlyList<EngineLine> Lines)>();
        var before = ReviewLines(move.FenBefore);
        MoveReview? review = null;
        if (before.Count > 0 && before[0] is not { ScoreCp: null, MateIn: null })
        {
            var after = before.Any(line => line.Move == move.Uci) ? null : ReviewLines(move.FenAfter);
            review = MoveReview.Create(move, before, after);
        }

        return () =>
        {
            lock (_drawLock)
            {
                session.ThrowIfCancellationRequested();
                foreach (var (key, lines) in additions)
                    _moveCache.Set(key, lines);
            }
            _pendingReview = null;
            PublishReview(review, session);
        };

        IReadOnlyList<EngineLine> ReviewLines(string fen)
        {
            token.ThrowIfCancellationRequested();
            string key = BuildEngineCacheKey(fen, fullStrength: true);
            if (_moveCache.TryGet(key, out var lines))
                return lines;

            // The board alone determines a terminal result, even when the
            // normal search is Elo-limited or the opponent replied immediately.
            if (fen == move.FenAfter && MoveReview.IsTerminal(move, out _))
                return [];

            int time = Math.Min(EngineMoveTimeMs ?? _config.EngineMoveTimeMs, 1000);
            lines = engine.AnalyzeFullStrength(fen, time, DefaultMultiPv, token);
            token.ThrowIfCancellationRequested();
            additions.Add((key, lines));
            return lines;
        }
    }

    private void PublishReview(MoveReview? review, CancellationToken token)
    {
        lock (_lock)
        {
            token.ThrowIfCancellationRequested();
            QueueReviewLocked(review);
        }
        DispatchNotifications();
    }

    private void QueueReviewLocked(MoveReview? review)
    {
        _review = review;
        QueueNotificationLocked(() => ReviewChanged?.Invoke(review));
    }

    private Task MarkStopped(CancellationTokenSource owner)
    {
        Task delivered;
        lock (_lock)
        {
            if (!ReferenceEquals(_cts, owner))
                return Task.CompletedTask;

            _cts = null;
            _starting = false;
            _loopTask = null;
            ResetTransientOverlayHold();
            delivered = QueueStatusLocked("Stopped");
        }

        DispatchNotifications();
        return delivered;
    }

    private void RaiseStatus(string status)
    {
        lock (_lock)
        {
            if (_cts?.IsCancellationRequested == true || status == _lastStatus)
                return;

            QueueStatusLocked(status);
        }

        DispatchNotifications();
    }

    // Reserve the order under _lock. One caller drains the queue outside it,
    // including notifications queued by concurrent or reentrant callers.
    private Task QueueStatusLocked(string status)
    {
        _lastStatus = status;
        return QueueNotificationLocked(() => StatusChanged?.Invoke(status));
    }

    private Task QueueNotificationLocked(Action notify)
    {
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _notifications.Enqueue((notify, delivered));
        return delivered.Task;
    }

    private void DispatchNotifications()
    {
        lock (_lock)
        {
            if (_dispatching)
                return;
            _dispatching = true;
        }

        while (true)
        {
            (Action Notify, TaskCompletionSource Delivered) next;
            lock (_lock)
            {
                if (!_notifications.TryDequeue(out next))
                {
                    _dispatching = false;
                    return;
                }
            }

            try
            {
                next.Notify();
            }
            catch (Exception ex)
            {
                // An observer must not strand the worker or interrupt shutdown.
                Trace.TraceError("Analysis notification handler failed: {0}", ex);
            }
            finally
            {
                next.Delivered.SetResult();
            }
        }
    }

    private void RaiseDebug(DebugInfo debugInfo) => DebugUpdated?.Invoke(debugInfo);
}

public interface IMoveOverlay
{
    void MarkUncertain(IReadOnlyList<string> squares);

    void ShowAnalysis(PositionAnalysis analysis);

    void Clear();

    void Reset(HintMode mode)
    {
        Clear();
        MarkUncertain([]);
    }
}

public sealed record DebugInfo(
    string Status,
    string? Fen,
    string? Placement,
    double? Confidence,
    IReadOnlyList<string> LowConfidenceSquares,
    IReadOnlyList<string> ChangedSquares,
    char SideToMove,
    bool Synced,
    int DesyncCount,
    string? SamplePath,
    TickTelemetry? Telemetry)
{
    public string? ProfileName { get; init; }

    public static DebugInfo Error(string status, string message, string? samplePath = null) =>
        new(
            status,
            Fen: null,
            Placement: message,
            Confidence: null,
            LowConfidenceSquares: [],
            ChangedSquares: [],
            SideToMove: '?',
            Synced: false,
            DesyncCount: 0,
            samplePath,
            Telemetry: null);
}

public sealed record TickTelemetry(
    double TotalMs,
    double CaptureMs,
    double VisionMs,
    double StateMs,
    double EngineMs,
    bool EngineCacheHit,
    string OverlayAction)
{
    public int? ClassifiedSquares { get; init; }
    public double? AnalysisMs { get; init; }
    public ProcessUsage? AppUsage { get; init; }
    public ProcessUsage? EngineUsage { get; init; }
}
