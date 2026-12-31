using System.Globalization;
using static ChessTrainer.App.Panel.Ui;
using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Windows.Media.Imaging;
using ChessTrainer.App.Overlay;
using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Calibration;
using ChessTrainer.Core.Capture;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;
using ChessTrainer.Core.Vision;
using CalibrationService = ChessTrainer.Core.Calibration.Calibration;
using Cv2 = OpenCvSharp.Cv2;
using Mat = OpenCvSharp.Mat;

namespace ChessTrainer.App.Panel;

public partial class ControlPanel : Window
{
    private const int MaxStatusLogLines = 500;

    private readonly ArrowOverlay _overlay;
    private readonly HintPresenter _presenter;
    private PositionAnalysis? _boardStudy;
    private long _viewVersion;
    private bool _busy;
    private AnalysisController? _controller;
    private readonly List<SessionGame> _games = [];
    private Action<string>? _statusHandler;
    private Action<DebugInfo>? _debugHandler;
    private Action<GameRecord>? _gameHandler;
    private Action<string>? _saveFailedHandler;
    private Action<BoardRegion>? _relocationHandler;
    private Action<BoardOrientation>? _sideHandler;
    private AppConfig _config;
    private string? _lastStatus;
    private int _lastStatusRepeatCount;
    private bool _dpiWarningShown;

    public ControlPanel(ArrowOverlay overlay, AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        ArgumentNullException.ThrowIfNull(config);

        _savedConfig = _config = ConfigStore.Normalize(config);
        Ui.Apply(_config.Language, _config.Theme);
        InitializeComponent();
        _overlay = overlay;
        _presenter = new HintPresenter(overlay, _config.HintMode);
        _presenter.Changed += OnHintChanged;
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        LoadConfigIntoControls(_config);
        PlayerCombo.SelectionChanged += (_, _) => ShowReview(null);
        HintModeCombo.SelectionChanged += (_, _) => ShowReview(null);
        SetSelectedEnum(LanguageBox, _config.Language);
        _studyFlipped = _config.BoardOrientation == BoardOrientation.BlackBottom;
        RefreshAppearance(_config.CompactMode);
        _ready = true;
        AppendStatus("Stopped");
        try
        {
            if (!_config.SetupDismissed && !ConfigStore.HasTemplates())
                OpenGuide();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendStatus(T($"Could not check templates. {ex.Message}", $"Şablonlar denetlenemedi. {ex.Message}"));
        }
        SourceInitialized += (_, _) => RegisterHotkeys();
        Closing += (_, e) =>
        {
            if (_importing)
            {
                _closeAfterImport = e.Cancel = true;
                return;
            }
            if (GuideOpen)
                DismissGuide();
            _updateCancellation.Cancel();
            UnregisterHotkeys();
            ShutdownController();
        };
    }

    public void ShutdownController()
    {
        if (_controller is null)
            return;

        _controller.Shutdown();
        _controller.GameSaveFailed -= _saveFailedHandler;
        _saveFailedHandler = null;
        _controller.GameChanged -= _gameHandler;
        _gameHandler = null;
        foreach (var game in _controller.RecordedGames)
            _games.Add(new SessionGame(T($"Recording {_games.Count + 1}", $"Kayıt {_games.Count + 1}"), game));
        HistoryButton.SetResourceReference(ContentProperty, "L.History");
        // FIX Phase 4.3: a replaced controller must not keep feeding the UI;
        // late events from its dying loop would pollute the next session's log.
        _controller.StatusChanged -= _statusHandler;
        _controller.DebugUpdated -= _debugHandler;
        _statusHandler = null;
        _debugHandler = null;
        _controller.ReviewChanged -= _reviewHandler;
        _controller.SideChanged -= _sideHandler;
        _sideHandler = null;
        _controller.BoardRelocated -= _relocationHandler;
        _relocationHandler = null;
        _reviewHandler = null;
        _controller = null;
        SetSessionStatus("Stopped");
    }

    private async Task StopAndDetachAsync()
    {
        if (_controller?.IsRunning == true)
            await StopAnalysisAsync();
        ShutdownController();
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        if (TrySaveSettings(out _))
            AppendStatus("Settings saved");
    }

    private void Start_Click(object sender, RoutedEventArgs e) => RunExclusive(StartAnalysis);
    private void Stop_Click(object sender, RoutedEventArgs e) => RunExclusive(StopAnalysisAsync);
    private void LocateBoard_Click(object sender, RoutedEventArgs e) => RunExclusive(LocateBoardAsync);
    private void Calibrate_Click(object sender, RoutedEventArgs e) => RunExclusive(CalibrateAsync);
    private void AutoCalibrate_Click(object sender, RoutedEventArgs e) => RunExclusive(AutoCalibrateAsync);
    private void Analyze_Click(object sender, RoutedEventArgs e) => RunExclusive(AnalyzeFenAsync);
    private void AnalyzeBoard_Click(object sender, RoutedEventArgs e) => RunExclusive(AnalyzeBoardAsync);

    private void History_Click(object sender, RoutedEventArgs e) => RunExclusive(async () =>
    {
        await StopAndDetachAsync();
        var window = new GameWindow(_games, _config) { Owner = this };
        if (window.ShowDialog() == true && window.StudyFen is { } fen)
        {
            ResetHints();
            if (_config.CompactMode)
                ChangeAppearance(_config with { CompactMode = false });
            Tabs.SelectedItem = StudyTab;
            LoadStudy(fen);
            FenBox.Focus();
            FenBox.BringIntoView();
            AppendStatus("Position loaded into Study Analyzer");
        }
    });

    private async void RunExclusive(Func<Task> operation)
    {
        if (_busy)
            return;

        if (_sessionStatus.StartsWith("Stopped:", StringComparison.Ordinal))
            SetSessionStatus("Stopped");
        _busy = true;
        Guide.IsEnabled = SetupButton.IsEnabled = false;
        FenBox.IsReadOnly = true;
        StudyControls.IsEnabled = LoadButton.IsEnabled = SaveButton.IsEnabled = CalibrationButtons.IsEnabled =
            RuntimeButtons.IsEnabled = HistoryButton.IsEnabled = AnalyzeButton.IsEnabled = AnalyzeBoardButton.IsEnabled = false;
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            AppendStatus($"Operation failed: {ex.Message}");
        }
        finally
        {
            StudyControls.IsEnabled = LoadButton.IsEnabled = SaveButton.IsEnabled = CalibrationButtons.IsEnabled =
                RuntimeButtons.IsEnabled = HistoryButton.IsEnabled = AnalyzeButton.IsEnabled = AnalyzeBoardButton.IsEnabled = true;
            FenBox.IsReadOnly = false;
            _busy = false;
            Guide.IsEnabled = SetupButton.IsEnabled = true;
        }
    }

    private void ResetHints(bool keepReview = false)
    {
        ShowActiveProfile(null);
        LowSquaresText.Text = "-";
        if (!keepReview)
            ShowReview(null);
        _boardStudy = null;
        StudyHintActions.Visibility = Visibility.Collapsed;
        StudyResultBox.Clear();
        _presenter.Reset(_config.HintMode);
    }

    private Task StartAnalysis()
    {
        if (_controller?.IsRunning == true)
        {
            AppendStatus("Already running");
            return Task.CompletedTask;
        }

        ResetHints();
        if (!TrySaveSettings(out var config))
            return Task.CompletedTask;

        if (config.BoardRegion.Width <= 0 || config.BoardRegion.Height <= 0)
        {
            AppendStatus("Board region must be positive before Start");
            return Task.CompletedTask;
        }

        WarnIfBoardCrossesDpiBoundary(config);
        MoveOffBoard(config.BoardRegion);
        ShutdownController();
        StartController(new AnalysisController(config, _presenter));
        return Task.CompletedTask;
    }

    internal void StartController(AnalysisController source)
    {
        _saveError = null;
        _controller = source;
        _statusHandler = status => OnControllerStatusChanged(source, status);
        _debugHandler = debug => OnControllerDebugUpdated(source, debug);
        _controller.StatusChanged += _statusHandler;
        _controller.DebugUpdated += _debugHandler;
        RecentMoves.Text = "";
        HistoryButton.SetResourceReference(ContentProperty, "L.StopReview");
        _gameHandler = game => Dispatcher.BeginInvoke(() =>
        {
            if (_controller != source)
                return;
            RecentMoves.Text = string.Join("   ", game.Moves.TakeLast(6).Select(m => m.Numbered));
        });
        _saveFailedHandler = error => OnGameSaveFailed(source, error);
        _controller.GameSaveFailed += _saveFailedHandler;
        _controller.GameChanged += _gameHandler;
        _relocationHandler = region => Dispatcher.BeginInvoke(() =>
        {
            if (_controller == source && source.IsRunning)
                ApplyRelocation(region);
        });
        _controller.BoardRelocated += _relocationHandler;
        _sideHandler = orientation => Dispatcher.BeginInvoke(() =>
        {
            if (_controller == source && source.IsRunning)
                ApplySide(orientation);
        });
        _controller.SideChanged += _sideHandler;
        _reviewHandler = review => OnReviewChanged(source, review);
        _controller.ReviewChanged += _reviewHandler;
        _controller.Start();
    }

    private string? _saveError;

    internal void OnGameSaveFailed(AnalysisController source, string error) => Dispatcher.BeginInvoke(() =>
    {
        if (_controller != source)
            return;
        _saveError = error;
        AppendStatus(StandingNotice);
    });

    private async Task StopAnalysisAsync()
    {
        try
        {
            if (_controller?.IsRunning == true)
                await _controller.StopAsync();
        }
        finally
        {
            ResetHints(keepReview: true);
        }
    }

    private void Hint_Click(object sender, RoutedEventArgs e) => _presenter.NextHint();
    private void Hide_Click(object sender, RoutedEventArgs e) => _presenter.Hide();

    private void OnHintChanged(HintView view)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnHintChanged(view));
            return;
        }

        if (view.Version <= _viewVersion)
            return;

        _viewVersion = view.Version;
        _lastHint = view;
        RenderHint(view);
    }

    private void RenderHint(HintView view)
    {
        ScoreText.Text = view.ScoreText;
        VerdictText.Text = Translate(view.Verdict);
        LineText.Text = view.LineText;
        DepthText.Text = view.Depth > 0 ? T($"Depth {view.Depth}", $"Derinlik {view.Depth}") : "";
        HintButton.IsEnabled = view.Available && !view.NoLegalMoves && view.Level < 3;
        HideButton.IsEnabled = view.Available && view.Level > 0;
        if (!view.Available || view.NoLegalMoves)
        {
            HintProgress.Text = view.Verdict is null ? T("Waiting for analysis.", "Analiz bekleniyor.") : "";
            if (_boardStudy is not null)
                StudyResultBox.Text = Translate(view.Verdict);
            return;
        }

        string ready = T("Ready. Press Hint", "Hazır. İpucu düğmesine bas") + (_hintKey is null ? "." : $" ({_hintKey}).");
        HintProgress.Text = view.Level switch
        {
            1 => T("Hint 1 of 3 · Piece", "İpucu 1/3 · Taş"),
            2 => T("Hint 2 of 3 · Area", "İpucu 2/3 · Bölge"),
            3 => T("Hint 3 of 3 · Moves", "İpucu 3/3 · Hamleler"),
            _ => ready,
        };

        if (_boardStudy is not null)
            StudyResultBox.Text = view.Level == 3 ? AnalysisText.Study(_boardStudy) : ready;
    }

    private async Task LocateBoardAsync()
    {
        await StopAndDetachAsync();
        ResetHints();
        if (!TrySaveSettings(out var baseConfig))
            return;
        var orientation = baseConfig.BoardOrientation;
        var player = baseConfig.PlayerColor;

        _overlay.Hide();
        Hide();
        try
        {
            while (true)
            {
                await Task.Delay(250);

                var (screenImage, screenLeft, screenTop) = ScreenCapture.CaptureFullScreen();
                using Mat screen = screenImage;

                BoardCandidate? candidate = BoardDetector.DetectBestBoard(screen);
                if (candidate is null)
                {
                    AppendStatus("Locate board: no reliable board found. Use Calibrate to select manually.");
                    return;
                }

                using Mat preview = BoardDetector.CreatePreviewImage(screen, candidate);
                string info =
                    $"Detected board: left={screenLeft + candidate.Left}, top={screenTop + candidate.Top}, " +
                    $"size={candidate.Width}x{candidate.Height}, confidence={candidate.Confidence:0.00}";

                SelectPreviewSide(screen, candidate, baseConfig.AutoDetectSide, ref orientation, ref player);
                var dialog = new CalibrationPreviewWindow(ToBitmapSource(preview), info, orientation, player);
                dialog.ShowDialog();
                orientation = dialog.SelectedOrientation;
                player = dialog.SelectedPlayer;

                if (dialog.Action == CalibrationPreviewAction.Retry)
                    continue;

                if (dialog.Action == CalibrationPreviewAction.Cancel)
                {
                    AppendStatus("Locate board cancelled");
                    return;
                }

                if (dialog.Action == CalibrationPreviewAction.Manual)
                {
                    await RunManualBoardLocationAsync(orientation, player, baseConfig);
                    return;
                }

                var region = new BoardRegion(
                    screenLeft + candidate.Left,
                    screenTop + candidate.Top,
                    candidate.Width,
                    candidate.Height);
                ApplyLocatedBoardConfig(baseConfig, region, orientation, player);
                return;
            }
        }
        catch (Exception ex)
        {
            AppendStatus($"Locate board error: {ex.Message}");
        }
        finally
        {
            Show();
            Activate();
            _overlay.Show();
        }
    }

    /// <summary>
    /// Live analysis reads the board from the screen, so this window must not
    /// cover it. Moves next to the board, or minimizes when there is no room.
    /// </summary>
    private void MoveOffBoard(BoardRegion region)
    {
        if (WindowState == WindowState.Minimized || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target)
            return;

        var board = Rect.Transform(
            new Rect(region.Left, region.Top, region.Width, region.Height), target.TransformFromDevice);
        if (WindowState == WindowState.Normal && !board.IntersectsWith(new Rect(Left, Top, ActualWidth, ActualHeight)))
            return;

        Rect area = SystemParameters.WorkArea;
        double roomLeft = board.Left - area.Left;
        double roomRight = area.Right - board.Right;
        double room = Math.Max(roomLeft, roomRight);
        if (!area.Contains(board) || room < MinWidth)
        {
            WindowState = WindowState.Minimized;
            return;
        }

        WindowState = WindowState.Normal;
        Width = Math.Min(Width, room);
        Left = roomRight >= roomLeft ? board.Right : board.Left - Width;
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight));
    }

    private void SwitchSide_Click(object sender, RoutedEventArgs e)
    {
        if (_controller?.IsRunning == true)
        {
            _controller.SwitchSide();
            return;
        }

        var orientation = ReadSelectedEnum<BoardOrientation>(BoardCombo).Opposite();
        ApplySide(orientation);
        AppendStatus(AnalysisController.SideStatus(orientation, detected: false));
    }

    private void ApplySide(BoardOrientation orientation)
    {
        _config = _config.WithBottomSide(orientation);
        ShowSides(_config);
        _overlay.SetOrientation(orientation);
    }

    private static void SelectPreviewSide(Mat screen, BoardCandidate candidate, bool detect,
        ref BoardOrientation orientation, ref PlayerColor player)
    {
        if (!detect)
            return;
        using var board = BoardDetector.CropCandidate(screen, candidate);
        if (BoardOrientationReader.Read(board) is { } bottom)
        {
            orientation = bottom;
            player = bottom.BottomColor();
        }
    }

    private void ApplyRelocation(BoardRegion region)
    {
        _config = _config with { BoardRegion = region };
        ShowRegion(region);
        _overlay.SetRegion(region);
        WarnIfBoardCrossesDpiBoundary(_config);
        MoveOffBoard(region);
        AppendStatus(T($"Board relocated to {region.Left}, {region.Top} ({region.Width}×{region.Height}).",
            $"Tahta taşındı · {region.Left}, {region.Top} ({region.Width}×{region.Height})."));
    }

    private void WarnIfBoardCrossesDpiBoundary(AppConfig config)
    {
        // FIX Phase 4.4: mixed-DPI multi-monitor setups make the overlay
        // arrows drift; warn once instead of failing silently.
        if (_dpiWarningShown || !MonitorDpiProbe.RegionDpiDiffersFromPrimary(config.BoardRegion))
            return;

        _dpiWarningShown = true;
        AppendStatus(T("Monitor scaling differs from the main screen. Arrows may drift. See README 'Known Limitations'.",
            "Ekran ölçekleri farklı. Oklar kayabilir. README dosyasındaki bilinen sınırlamalara bak."));
    }

    private async Task CalibrateAsync()
    {
        await StopAndDetachAsync();
        ResetHints();
        if (!TryReadCalibrationDraft(out var draft))
            return;
        var orientation = draft.BoardOrientation;
        var player = draft.PlayerColor;

        _overlay.Hide();
        Hide();
        try
        {
            await RunManualCalibrationAsync(orientation, player, draft);
        }
        catch (Exception ex)
        {
            AppendStatus($"Calibration error: {ex.Message}");
        }
        finally
        {
            Show();
            Activate();
            _overlay.Show();
        }
    }

    private async Task AutoCalibrateAsync()
    {
        await StopAndDetachAsync();
        ResetHints();
        if (!TryReadCalibrationDraft(out var draft))
            return;
        var orientation = draft.BoardOrientation;
        var player = draft.PlayerColor;

        _overlay.Hide();
        Hide();
        try
        {
            while (true)
            {
                // Let the desktop repaint without our windows before capturing.
                await Task.Delay(250);

                var (screenImage, screenLeft, screenTop) = ScreenCapture.CaptureFullScreen();
                using Mat screen = screenImage;

                BoardCandidate? candidate = BoardDetector.DetectBestBoard(screen);
                if (candidate is null)
                {
                    AppendStatus("Auto calibrate: no reliable board found. Use Calibrate to select manually.");
                    return;
                }

                using Mat preview = BoardDetector.CreatePreviewImage(screen, candidate);
                string info =
                    $"Detected board: left={screenLeft + candidate.Left}, top={screenTop + candidate.Top}, " +
                    $"size={candidate.Width}x{candidate.Height}, confidence={candidate.Confidence:0.00}";

                SelectPreviewSide(screen, candidate, draft.AutoDetectSide, ref orientation, ref player);
                var dialog = new CalibrationPreviewWindow(ToBitmapSource(preview), info, orientation, player);
                dialog.ShowDialog();
                orientation = dialog.SelectedOrientation;
                player = dialog.SelectedPlayer;

                if (dialog.Action == CalibrationPreviewAction.Retry)
                    continue;

                if (dialog.Action == CalibrationPreviewAction.Cancel)
                {
                    AppendStatus("Auto calibration cancelled");
                    return;
                }

                if (dialog.Action == CalibrationPreviewAction.Manual)
                {
                    await RunManualCalibrationAsync(orientation, player, draft);
                    return;
                }

                // Approve: only now is anything written, via the Phase 10
                // staged save + quality gate + rollback path.
                var region = new BoardRegion(
                    screenLeft + candidate.Left,
                    screenTop + candidate.Top,
                    candidate.Width,
                    candidate.Height);
                using Mat board = BoardDetector.CropCandidate(screen, candidate);
                ApplyCalibrationResult(
                    CalibrationService.SaveValidatedCalibration(board, region, orientation, player,
                        settings: draft));
                return;
            }
        }
        catch (Exception ex)
        {
            AppendStatus($"Auto calibration error: {ex.Message}");
        }
        finally
        {
            Show();
            Activate();
            _overlay.Show();
        }
    }

    private async Task<bool> RunManualCalibrationAsync(BoardOrientation orientation, PlayerColor player, AppConfig draft)
    {
        var selector = new BoardSelectorWindow();
        selector.ShowDialog();
        BoardRegion? region = selector.SelectedRegion;
        if (region is null)
        {
            AppendStatus("Calibration cancelled");
            return false;
        }

        // Let the desktop repaint without our windows before capturing.
        await Task.Delay(200);

        using Mat board = CaptureSelection(region, out var boardRegion, out _);
        return ApplyCalibrationResult(
            CalibrationService.SaveValidatedCalibration(board, boardRegion, orientation, player,
                settings: draft));
    }

    private async Task<bool> RunManualBoardLocationAsync(
        BoardOrientation orientation,
        PlayerColor player,
        AppConfig baseConfig)
    {
        var selector = new BoardSelectorWindow();
        selector.ShowDialog();
        BoardRegion? region = selector.SelectedRegion;
        if (region is null)
        {
            AppendStatus("Locate board cancelled");
            return false;
        }

        await Task.Delay(200);

        using Mat board = CaptureSelection(region, out var boardRegion, out bool snapped);
        ApplyLocatedBoardConfig(baseConfig, boardRegion, orientation, player);
        if (!snapped)
            AppendStatus(T("No clear board edges in the selection. The exact area you drew was saved.",
                "Seçimde net tahta kenarı bulunamadı. Çizdiğin alan aynen kaydedildi."));
        return true;
    }

    private Mat CaptureSelection(BoardRegion selected, out BoardRegion region, out bool snapped)
    {
        var (screenImage, left, top) = ScreenCapture.CaptureFullScreen();
        using Mat screen = screenImage;
        var board = BoardDetector.SnapSelection(screen,
            new OpenCvSharp.Rect(selected.Left - left, selected.Top - top, selected.Width, selected.Height));
        snapped = board is not null;
        if (board is null)
        {
            region = selected;
            return ScreenCapture.CaptureRegion(selected);
        }

        region = new BoardRegion(left + board.Left, top + board.Top, board.Width, board.Height);
        AppendStatus($"Manual selection refined to board: left={region.Left}, top={region.Top}, size={region.Width}x{region.Height}, confidence={board.Confidence:0.00}");
        return BoardDetector.CropCandidate(screen, board);
    }

    private bool ApplyCalibrationResult(CalibrationResult result)
    {
        if (result.Config is null)
        {
            AppendStatus($"Calibration failed: {result.Message}");
            if (result.Status == "quality_failed" && !GuideOpen)
            {
                AppendStatus(T("Existing calibration kept. Calibrate in the starting position. For puzzles, use Locate board, set Turn and Analyze screen.",
                    "Kalibrasyon korundu. Başlangıç konumunda kalibre et. Bulmacalarda tahtayı bul, hamle sırasını seç ve ekranı analiz et."));
            }
            return false;
        }

        AdoptSettings(result.Config);
        LoadConfigIntoControls(_config);
        _presenter.Reset(_config.HintMode);
        _overlay.ReloadConfig();
        AppendStatus(T($"Calibrated {_config.PieceProfile}. {result.Message}", $"{_config.PieceProfile} kalibre edildi. {result.Message}"));
        return true;
    }

    private void ApplyLocatedBoardConfig(
        AppConfig baseConfig,
        BoardRegion region,
        BoardOrientation orientation,
        PlayerColor player)
    {
        var config = ConfigStore.Normalize(baseConfig with
        {
            BoardRegion = region,
            BoardOrientation = orientation,
            PlayerColor = player,
        });

        ConfigStore.Save(config);
        AdoptSettings(config);
        LoadConfigIntoControls(_config);
        _overlay.ReloadConfig();
        AppendStatus(
            $"Board located: left={region.Left}, top={region.Top}, size={region.Width}x{region.Height}. Existing templates kept.");
    }

    internal bool TryReadCalibrationDraft(out AppConfig draft)
    {
        try
        {
            // The selected board will replace the draft coordinates.
            draft = ReadConfigFromControls(_config.BoardRegion);
            return true;
        }
        catch (Exception ex)
        {
            draft = _config;
            AppendStatus($"Settings error: {ex.Message}");
            return false;
        }
    }

    private static BitmapSource ToBitmapSource(Mat image)
    {
        Cv2.ImEncode(".png", image, out byte[] data);
        using var stream = new MemoryStream(data);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = stream;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private async Task AnalyzeFenAsync()
    {
        await StopAndDetachAsync();
        ResetHints();
        if (!LoadStudy(FenBox.Text))
            return;
        string fen = _study.Fen;

        if (!TrySaveSettings(out var config))
            return;

        StudyResultBox.Text = T("Analyzing…", "Analiz ediliyor…");
        FenDebugBox.Text = fen;
        AppendStatus("Study analyzer started");

        try
        {
            var moves = await Task.Run(() =>
            {
                using var engine = new StockfishEngine(options: EngineOptions.FromConfig(config));
                return engine.GetRecommendedMoves(fen, Math.Max(1000, config.EngineMoveTimeMs), AnalysisController.DefaultMultiPv);
            }).ConfigureAwait(true);

            char side = fen.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1][0];
            StudyResultBox.Text = Translate(AnalysisText.Study(new PositionAnalysis(fen, side, moves)));
            AppendStatus("Study analyzer finished");
        }
        catch (Exception ex)
        {
            StudyResultBox.Text = ex.Message;
            AppendStatus($"Study analyzer error: {ex.Message}");
        }
    }

    private async Task AnalyzeBoardAsync()
    {
        await StopAndDetachAsync();
        ResetHints();
        PlayerColor sideToMove;
        try
        {
            sideToMove = ReadSelectedEnum<PlayerColor>(SideToMoveCombo);
        }
        catch (Exception ex)
        {
            AppendStatus($"Select side to move before board analysis: {ex.Message}");
            return;
        }

        if (!TrySaveSettings(out var config))
            return;

        if (config.BoardRegion.Width <= 0 || config.BoardRegion.Height <= 0)
        {
            AppendStatus("Board region must be positive before analyzing the current board");
            return;
        }

        WarnIfBoardCrossesDpiBoundary(config);
        StudyResultBox.Text = T("Analyzing board…", "Tahta analiz ediliyor…");
        FenDebugBox.Text = string.Empty;
        AppendStatus("Board analyzer started");

        BoardSnapshotAnalysis analysis;
        _overlay.Hide();
        Hide();
        try
        {
            await Task.Delay(250).ConfigureAwait(true);
            analysis = await Task.Run(() =>
            {
                var analyzer = new BoardSnapshotAnalyzer(config);
                return analyzer.Analyze(
                    sideToMove,
                    Math.Max(1000, config.EngineMoveTimeMs),
                    AnalysisController.DefaultMultiPv);
            }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            analysis = new BoardSnapshotAnalysis(false, ex.Message, null, null, []);
        }
        finally
        {
            Show();
            Activate();
            _overlay.Show();
        }

        FenDebugBox.Text = analysis.Fen ?? analysis.Vision?.Placement ?? string.Empty;
        if (analysis.RelocatedRegion is { } relocated)
            ApplyRelocation(relocated);
        if (analysis.DetectedOrientation is { } orientation)
        {
            ApplySide(orientation);
            sideToMove = orientation.BottomColor();
            AppendStatus(AnalysisController.SideStatus(orientation, detected: true));
        }
        ShowActiveProfile(analysis.Vision?.ProfileName);
        if (analysis.Vision is { } observed)
        {
            _presenter.MarkUncertain(observed.LowConfidenceSquares);
            LowSquaresText.Text = observed.LowConfidenceSquares.Count == 0
                ? "-" : string.Join(", ", observed.LowConfidenceSquares);
        }
        if (analysis.Ok && analysis.Fen is not null && !LoadStudy(analysis.Fen))
            return;

        if (!analysis.Ok)
        {
            StudyResultBox.Text = Translate(analysis.Message);
            AppendStatus(T($"Board analyzer failed: {analysis.Message}", $"Tahta analizi başarısız. {Translate(analysis.Message)}"));
            return;
        }

        _boardStudy = new PositionAnalysis(analysis.Fen!, ConfigHelpers.ColorToSide(sideToMove), analysis.Moves);
        StudyHintActions.Visibility = Visibility.Visible;
        _presenter.ShowAnalysis(_boardStudy);
        AppendStatus("Board analyzer finished");
    }

    private bool TrySaveSettings(out AppConfig config)
    {
        config = _config;
        if (_controller?.IsRunning == true)
        {
            AppendStatus("Stop before saving settings");
            return false;
        }

        try
        {
            config = ConfigStore.Normalize(ReadConfigFromControls());
            ConfigStore.Save(config);
            bool modeChanged = _config.HintMode != config.HintMode;
            AdoptSettings(config);
            if (modeChanged)
                ResetHints();
            _overlay.ReloadConfig();
            return true;
        }
        catch (Exception ex)
        {
            AppendStatus($"Settings error: {ex.Message}");
            return false;
        }
    }

    private AppConfig ReadConfigFromControls(BoardRegion? calibratedRegion = null)
    {
        var player = ReadSelectedEnum<PlayerColor>(PlayerCombo);
        var orientation = ReadSelectedEnum<BoardOrientation>(BoardCombo);
        var initialSideToMove = ReadSelectedEnum<PlayerColor>(SideToMoveCombo);
        bool engineLimitStrength = ReadEngineLimitStrength();
        if (!Hotkey.ValidSet(KeyHintBox.Text, KeyHideBox.Text, KeyStartBox.Text, KeyBetterBox.Text))
            throw new FormatException(T("Shortcuts must be valid and unique.", "Kısayollar geçerli ve birbirinden farklı olmalı."));
        return _config with
        {
            PlayerColor = player,
            BoardOrientation = orientation,
            InitialSideToMove = initialSideToMove,
            HintMode = ReadSelectedEnum<HintMode>(HintModeCombo),
            BoardRegion = calibratedRegion ?? new BoardRegion(
                ParseInt(LeftBox.Text, nameof(AppConfig.BoardRegion)),
                ParseInt(TopBox.Text, nameof(AppConfig.BoardRegion)),
                ReadRange(WidthBox, T("Width", "Genişlik"), 0, int.MaxValue),
                ReadRange(HeightBox, T("Height", "Yükseklik"), 0, int.MaxValue)),
            AutoSaveGames = AutoSaveCheck.IsChecked == true,
            DebugSaveFailedScreenshots = DebugCheck.IsChecked == true,
            PieceProfile = PieceProfiles.Validate(ProfileCombo.Text),
            AutoSelectProfile = AutoProfileCheck.IsChecked == true,
            AutoLocateBoard = AutoLocateCheck.IsChecked == true,
            AutoDetectSide = AutoSideCheck.IsChecked == true,
            EngineMoveTimeMs = ReadRange(EngineMoveTimeBox, T("Time", "Süre"), 50, 60_000),
            EngineThreads = ReadRange(ThreadsBox, T("Threads", "İş parçacığı"), 0, Environment.ProcessorCount),
            EngineHashMb = ReadRange(HashBox, T("Hash", "Önbellek"), 16, 4096),
            VisionMinConfidence = ReadConfidence(),
            VisionMaxLowConfidenceSquares = ReadRange(LowLimitBox, T("Uncertain squares", "Belirsiz kareler"), 0, 64),
            HotkeyHint = KeyHintBox.Text.Trim(),
            HotkeyHide = KeyHideBox.Text.Trim(),
            HotkeyStartStop = KeyStartBox.Text.Trim(),
            HotkeyBetterMove = KeyBetterBox.Text.Trim(),
            EngineLimitStrength = engineLimitStrength,
            EngineElo = engineLimitStrength
                ? ReadRange(EngineEloBox, "Elo", AppConfig.MinEngineElo, AppConfig.MaxEngineElo)
                : _config.EngineElo,
        };
    }

    private void LoadConfigIntoControls(AppConfig config)
    {
        ProfileCombo.ItemsSource = PieceProfiles.Names().Append(config.PieceProfile)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        ProfileCombo.Text = config.PieceProfile;
        AutoProfileCheck.IsChecked = config.AutoSelectProfile;
        AutoLocateCheck.IsChecked = config.AutoLocateBoard;
        AutoSideCheck.IsChecked = config.AutoDetectSide;
        SetSelectedEnum(HintModeCombo, config.HintMode);
        if (GuideOpen)
            SetSelectedEnum(GuideSide, config.BoardOrientation);
        ShowSides(config);
        SetSelectedStrength(config.EngineLimitStrength);
        EngineMoveTimeBox.Text = config.EngineMoveTimeMs.ToString(CultureInfo.InvariantCulture);
        EngineEloBox.Text = config.EngineElo.ToString(CultureInfo.InvariantCulture);
        UpdateEngineEloEnabled();
        ThreadsBox.Text = config.EngineThreads.ToString(CultureInfo.InvariantCulture);
        HashBox.Text = config.EngineHashMb.ToString(CultureInfo.InvariantCulture);
        ConfidenceBox.Text = config.VisionMinConfidence.ToString(CultureInfo.InvariantCulture);
        LowLimitBox.Text = config.VisionMaxLowConfidenceSquares.ToString(CultureInfo.InvariantCulture);
        KeyHintBox.Text = config.HotkeyHint;
        KeyHideBox.Text = config.HotkeyHide;
        KeyStartBox.Text = config.HotkeyStartStop;
        KeyBetterBox.Text = config.HotkeyBetterMove;
        AutoSaveCheck.IsChecked = config.AutoSaveGames;
        DebugCheck.IsChecked = config.DebugSaveFailedScreenshots;
        ShowRegion(config.BoardRegion);
    }

    private void ShowSides(AppConfig config)
    {
        SetSelectedEnum(PlayerCombo, config.PlayerColor);
        SetSelectedEnum(BoardCombo, config.BoardOrientation);
        SetSelectedEnum(SideToMoveCombo, config.InitialSideToMove);
    }

    private void ShowRegion(BoardRegion region)
    {
        LeftBox.Text = region.Left.ToString(CultureInfo.InvariantCulture);
        TopBox.Text = region.Top.ToString(CultureInfo.InvariantCulture);
        WidthBox.Text = region.Width.ToString(CultureInfo.InvariantCulture);
        HeightBox.Text = region.Height.ToString(CultureInfo.InvariantCulture);
    }

    private void SetSessionStatus(string status)
    {
        _sessionStatus = status;
        CurrentStatusText.Text = Translate(status);
    }

    internal void OnControllerStatusChanged(AnalysisController source, string status)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_controller != source)
                return;
            if (status == "Stopped")
            {
                HistoryButton.SetResourceReference(ContentProperty, "L.History");
                if (_sessionStatus.StartsWith("Stopped:", StringComparison.Ordinal))
                    return;
            }
            SetSessionStatus(status);
            AppendStatus(status);
        });
    }

    private string? _activeProfile;
    private void ShowActiveProfile(string? name)
    {
        _activeProfile = name;
        ActiveProfileText.Text = name is null ? "" : T($"Matching with {name}", $"Kullanılan profil · {name}");
    }

    internal void OnControllerDebugUpdated(AnalysisController source, DebugInfo debug)
    {
        Dispatcher.BeginInvoke(() =>
        {
            // The fatal report arrives after the session has ended and clears its readings.
            if (_controller != source || (!source.IsRunning && debug.Status != "Fatal"))
                return;
            ConfidenceText.Text = debug.Confidence?.ToString("0.000", CultureInfo.InvariantCulture) ?? "-";
            ShowActiveProfile(debug.ProfileName);
            SideText.Text = debug.SideToMove == '?' ? "-" : debug.SideToMove.ToString();
            DesyncText.Text = debug.DesyncCount.ToString(CultureInfo.InvariantCulture);
            LowSquaresText.Text = debug.LowConfidenceSquares.Count == 0
                ? "-"
                : string.Join(", ", debug.LowConfidenceSquares);
            FenReadout.Text = debug.Fen ?? debug.Placement ?? string.Empty;
            _telemetry = debug.Telemetry;
            PerformanceText.Text = FormatTelemetry(_telemetry);
        });
    }

    private void EngineStrengthCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateEngineEloEnabled();

    private void UpdateEngineEloEnabled()
    {
        if (EngineEloBox is not null)
            EngineEloBox.IsEnabled = ReadEngineLimitStrengthOrDefault();
    }

    private bool ReadEngineLimitStrength()
    {
        if (EngineStrengthCombo.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
            throw new InvalidOperationException("EngineStrengthCombo has no selected value.");

        return tag switch
        {
            "Full" => false,
            "LimitElo" => true,
            _ => throw new InvalidOperationException($"EngineStrengthCombo contains invalid value '{tag}'."),
        };
    }

    private bool ReadEngineLimitStrengthOrDefault()
    {
        try
        {
            return ReadEngineLimitStrength();
        }
        catch
        {
            return false;
        }
    }

    private void SetSelectedStrength(bool limitStrength)
    {
        string tag = limitStrength ? "LimitElo" : "Full";
        foreach (ComboBoxItem item in EngineStrengthCombo.Items)
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                EngineStrengthCombo.SelectedItem = item;
                return;
            }
        }
    }

    private TickTelemetry? _telemetry;
    private static string FormatTelemetry(TickTelemetry? telemetry)
    {
        if (telemetry is null)
            return "-";

        static string Usage(ProcessUsage? usage)
        {
            if (usage is null)
                return "-";
            string cpu = usage.CpuPercent is double percent
                ? FormattableString.Invariant($"{percent:0.0}%") : "-";
            return FormattableString.Invariant($"CPU {cpu} · RAM {usage.WorkingSetMiB:0} MiB");
        }

        if (Turkish)
        {
            string timing = telemetry.AnalysisMs is double ms
                ? $"ipucu {ms:0.0} ms | motor {telemetry.EngineMs:0.0} ms | önbellek {(telemetry.EngineCacheHit ? "isabet" : "ıskalama")}"
                : "ipucu -";
            string cells = telemetry.ClassifiedSquares is int n ? $" ({n} kare)" : "";
            return $"döngü {telemetry.TotalMs:0.0} ms | yakalama {telemetry.CaptureMs:0.0} | tanıma {telemetry.VisionMs:0.0}{cells} | durum {telemetry.StateMs:0.0} | {Translate(telemetry.OverlayAction)}\n"
                + $"{timing}\nUygulama {Usage(telemetry.AppUsage)}   |   Stockfish {Usage(telemetry.EngineUsage)}";
        }

        string hint = telemetry.AnalysisMs is double latency
            ? FormattableString.Invariant($"hint {latency:0.0} ms | engine {telemetry.EngineMs:0.0} ms | cache {(telemetry.EngineCacheHit ? "hit" : "miss")}")
            : "hint -";
        string squares = telemetry.ClassifiedSquares is int count ? $" ({count} squares)" : "";
        return FormattableString.Invariant(
            $"tick {telemetry.TotalMs:0.0} ms | capture {telemetry.CaptureMs:0.0} | vision {telemetry.VisionMs:0.0}{squares} | state {telemetry.StateMs:0.0} | {telemetry.OverlayAction}\n")
            + $"{hint}\nApp {Usage(telemetry.AppUsage)}   |   Stockfish {Usage(telemetry.EngineUsage)}";
    }

    // Tracking statuses follow each other quickly. This one must stay readable.
    private string StandingNotice => _saveError is not null
        ? T($"Could not save game. {_saveError}", $"Oyun kaydedilemedi. {_saveError}")
        : _controller is { IsRunning: true, SideUnreadable: true } ? Translate(AnalysisController.SideUnreadableStatus) : "";

    private void AppendStatus(string status)
    {
        status = Translate(status);
        if (GuideOpen && _step == 2)
            GuideResult.Text = status;
        else
            Notice.Text = Tabs.SelectedItem == LiveTab && status == CurrentStatusText.Text ? StandingNotice : status;
        // FIX Phase 3.1: collapse repeats and cap the line count so the log
        // stays readable and bounded (~2 entries/second while running).
        if (string.Equals(status, _lastStatus, StringComparison.Ordinal) && StatusLog.Text.Length > 0)
        {
            _lastStatusRepeatCount++;
            ReplaceLastStatusLine($"{DateTime.Now:HH:mm:ss}  {status} (x{_lastStatusRepeatCount})");
        }
        else
        {
            _lastStatus = status;
            _lastStatusRepeatCount = 1;
            string line = $"{DateTime.Now:HH:mm:ss}  {status}";
            StatusLog.AppendText(StatusLog.Text.Length == 0 ? line : Environment.NewLine + line);
            TrimStatusLog();
        }

        StatusLog.ScrollToEnd();
    }

    private void ReplaceLastStatusLine(string line)
    {
        string text = StatusLog.Text;
        int index = text.LastIndexOf(Environment.NewLine, StringComparison.Ordinal);
        StatusLog.Text = index < 0 ? line : text[..(index + Environment.NewLine.Length)] + line;
    }

    private void TrimStatusLog()
    {
        string[] lines = StatusLog.Text.Split(Environment.NewLine);
        if (lines.Length <= MaxStatusLogLines)
            return;

        StatusLog.Text = string.Join(Environment.NewLine, lines[^MaxStatusLogLines..]);
    }

    private static string NormalizeFenInput(string input) =>
        string.Equals(input, "startpos", StringComparison.OrdinalIgnoreCase)
            ? GameLogic.BuildFen(GameLogic.StartPlacement, 'w', "KQkq")
            : input;

    private static int ParseInt(string value, string fieldName)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result))
            throw new FormatException(T($"{fieldName} contains an invalid integer.", "Tahta koordinatları tam sayı olmalı."));

        return result;
    }

    private static T ReadSelectedEnum<T>(ComboBox comboBox)
        where T : struct, Enum
    {
        if (comboBox.SelectedItem is not ComboBoxItem item || item.Tag is not string tag)
            throw new InvalidOperationException($"{comboBox.Name} has no selected value.");

        if (!Enum.TryParse<T>(tag, ignoreCase: false, out var value))
            throw new InvalidOperationException($"{comboBox.Name} contains invalid value '{tag}'.");

        return value;
    }

    private static void SetSelectedEnum<T>(ComboBox comboBox, T value)
        where T : struct, Enum
    {
        string tag = value.ToString();
        foreach (ComboBoxItem item in comboBox.Items)
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }
    }
}
