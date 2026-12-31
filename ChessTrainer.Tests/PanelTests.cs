using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ChessTrainer.App.Overlay;
using ChessTrainer.App.Panel;
using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Coaching;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;

namespace ChessTrainer.Tests;

public class PanelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Skipping_and_practicing_early_offer_the_whole_queue_in_priority_order(bool early)
    {
        var now = DateTimeOffset.UtcNow;
        var book = new PracticeBook();
        var round = new PracticeRound();
        var a = new PracticePuzzle(GameRecord.StandardStart, "e2e4", "e4", "Position", "", "", 30);
        var b = a with { Solution = "d2d4", San = "d4", Loss = 20 };
        var c = a with { Solution = "g1f3", San = "Nf3", Loss = 10 };
        PracticePuzzle Next() => round.Next(book.Queue([c, a, b], now))!.Puzzle;
        if (early)
            foreach (var puzzle in new[] { a, b, c })
                book.Record(puzzle, true, now);

        Assert.Equal(a, Next());
        Assert.Equal(b, Next());
        book.Record(b, false, now);
        now = now.AddMinutes(10);
        Assert.Equal(c, Next());
        Assert.Equal(early ? b : a, Next());
        round.Reset();
        Assert.Equal(early ? b : a, Next());
        Assert.Null(round.Next([]));
    }

    [Fact]
    public void Panel_renders_both_layouts_and_languages_and_moves_pieces()
    {
        if (!Environment.UserInteractive)
            return;

        // One WPF Application per process. No global keys. Settings use the isolated test directory.
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try
            {
                var config = new AppConfig
                {
                    Language = UiLanguage.English, HotkeyHint = "", HotkeyHide = "",
                    HotkeyStartStop = "", HotkeyBetterMove = ""
                };
                var overlay = new ArrowOverlay(config);
                CheckGuide(Open(config with { CompactMode = true }));
                config.SetupDismissed = true;
                var panel = Open(config);
                ControlPanel Open(AppConfig settings)
                {
                    var window = new ControlPanel(overlay, settings)
                    {
                        ShowActivated = false, Opacity = 0, ShowInTaskbar = false
                    };
                    window.Show();
                    app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    return window;
                }

                CheckCoachCancellation(config);
                CheckSideControls(panel, config, overlay);
                Assert.Equal("Start", panel.StartButton.Content);
                Assert.True(panel.LiveSetup.IsVisible);
                Assert.False(panel.Topmost);
                Assert.Equal("Keep on top", panel.PinButton.ToolTip);
                Assert.False(panel.StatusLog.IsVisible);
                var light = panel.Background;
                panel.Tabs.SelectedItem = panel.DebugTab;
                panel.UpdateLayout();
                Assert.True(panel.StatusLog.IsVisible);
                Assert.False(panel.StartButton.IsVisible);
                panel.Tabs.SelectedItem = panel.StudyTab;
                panel.UpdateLayout();
                Assert.Equal(64, panel.StudySquares.Children.Count);
                Grid Cell(string name) => panel.StudySquares.Children.OfType<Grid>().Single(g => Equals(g.ToolTip, name));
                void Choose(string name) => Cell(name).RaiseEvent(
                    new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                Choose("e2");
                Assert.Equal(Brushes.Khaki, Cell("e4").Background);
                Choose("e4");
                Assert.EndsWith(" b KQkq e3 0 1", panel.FenBox.Text);
                panel.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(panel.RedoButton.IsEnabled);
                panel.FenBox.Text = "invalid";
                panel.LoadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("Invalid FEN", panel.StudyResultBox.Text);
                Assert.True(panel.RedoButton.IsEnabled);
                panel.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Contains("4P3", panel.FenBox.Text);
                panel.FlipButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Cell("h1"), panel.StudySquares.Children[0]);
                panel.NewBoardButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(panel.UndoButton.IsEnabled);
                panel.Tabs.SelectedItem = panel.SettingsTab;
                panel.UpdateLayout();
                Assert.True(panel.KeyStartBox.IsVisible);
                panel.ConfidenceBox.Text = "1.1";
                panel.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Contains("Confidence", panel.Notice.Text);
                panel.ConfidenceBox.Text = "0,61";
                panel.KeyStartBox.Text = "Ctrl+F7";
                panel.KeyHintBox.Text = "ctrl+f7";
                panel.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Contains("unique", panel.Notice.Text);
                Assert.Multiple(
                    () =>
                    {
                        panel.Tabs.SelectedItem = panel.StudyTab;
                        panel.FenBox.Text = "invalid";
                        Choose("e2");
                        Assert.StartsWith("Load the edited FEN", panel.Notice.Text);
                        panel.FenBox.Text = GameRecord.StandardStart;
                        panel.LoadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Empty(panel.Notice.Text);
                        panel.FenBox.Text = "invalid";
                        Choose("e2");
                        panel.FenBox.Text = "startpos";
                        Choose("e2");
                        Choose("e4");
                        Assert.Empty(panel.Notice.Text);
                        panel.Notice.Text = "Other error";
                        panel.LoadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Equal("Other error", panel.Notice.Text);
                    },
                    () =>
                    {
                        panel.WidthBox.Text = "bad";
                        panel.LeftBox.Clear();
                        panel.Notice.Text = "";
                        Assert.False(panel.TryReadCalibrationDraft(out _));
                        Assert.Contains("unique", panel.Notice.Text);
                        panel.KeyHintBox.Clear();
                        panel.EngineMoveTimeBox.Text = "49";
                        Assert.False(panel.TryReadCalibrationDraft(out _));
                        Assert.Contains("Time", panel.Notice.Text);
                        panel.EngineMoveTimeBox.Text = "451";
                        Assert.True(panel.TryReadCalibrationDraft(out var draft));
                        Assert.Equal(451, draft.EngineMoveTimeMs);
                        Assert.Equal(config.BoardRegion, draft.BoardRegion);
                    },
                    () => CheckEngineUpdate(panel),
                    () => CheckControllerHandoff(panel, config, overlay),
                    () => CheckFatalStatus(Open(config with { CompactMode = true }), config, overlay));
                panel.Close();

                var compact = Open(config with { CompactMode = true, AlwaysOnTop = true, Language = UiLanguage.Turkish, Theme = UiTheme.Dark });
                Assert.NotEqual(light.ToString(), compact.Background.ToString());
                Assert.Equal("Başlat", compact.StartButton.Content);
                Assert.True(compact.SwitchSideButton.IsVisible);
                Assert.Equal("Taraf değiştir", compact.SwitchSideButton.Content);
                Assert.Equal("Tarafı otomatik bul", compact.AutoSideCheck.Content);
                Assert.Equal("Genişlet", compact.CompactButton.Content);
                Assert.True(compact.Topmost);
                Assert.True(compact.PinButton.IsVisible);
                Assert.Equal("Üstte tutmayı bırak", compact.PinButton.ToolTip);
                Assert.True(compact.Width < 400);
                Assert.True(compact.StartButton.IsVisible);
                Assert.False(compact.LiveSetup.IsVisible);
                Assert.False(compact.StudyTab.IsVisible);
                Assert.Equal("Beyaz 3 hamlede mat eder", Ui.Translate("White mates in 3"));
                Assert.Equal("Siyah üstün", Ui.Translate("Black is better"));
                Assert.Contains("çatal", Ui.Explain("The knight on d5 attacks the king on e7 and the rook on c7 at once."));
                Assert.Contains("Qg7# oyunu hemen bitirir.", Ui.Explain("Missed mate in 1. Qg7# ends the game immediately."));
                Assert.EndsWith("1. Qf7 ile %50,0.", Ui.Explain(
                    "Estimated chance for White with Qg7# is 100.0% versus 50.0% after 1. Qf7."));
                Assert.Equal("23... Kh8 sonrasında Stockfish rakibe Qg7# öneriyor.", Ui.Explain(
                    "After 23... Kh8, Stockfish suggests Qg7# for the opponent."));
                compact.Close();
                overlay.Close();
            }
            catch (Exception ex) { failure = ex; }
            finally { app.Shutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void CheckGuide(ControlPanel panel)
    {
        void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
        using var folder = new StockfishUpdaterTests.EngineFolder();
        var server = new StockfishUpdaterTests.Server("sf_20");
        panel.Updater = folder.Updater(server, "Stockfish 19");
        Assert.True(panel.WelcomeStep.IsVisible);
        Assert.False(panel.Tabs.IsVisible);
        Assert.True(panel.Appearance.IsVisible);
        Assert.True(panel.Width >= 800);
        Assert.False(panel.GuideBack.IsEnabled);
        Assert.Contains("1 of 4", panel.GuideCounter.Text);
        Assert.Equal("ChessTrainer 1.1.0", panel.VersionText.Text);
        Assert.True(panel.AutoSaveCheck.IsChecked);
        var imported = ConfigStore.Load() with
        {
            Language = UiLanguage.English, CompactMode = true, HotkeyStartStop = "", HotkeyHint = "",
            HotkeyHide = "", HotkeyBetterMove = "", EngineMoveTimeMs = 615, AutoSaveGames = false
        };
        ConfigStore.Save(imported, Path.Combine(folder.Path, "config.json"));
        var load = panel.ImportOldAsync(folder.Path);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            return load.IsCompletedSuccessfully;
        }, TimeSpan.FromSeconds(3)));
        Assert.Equal("615", panel.EngineMoveTimeBox.Text);
        Assert.False(panel.AutoSaveCheck.IsChecked);
        Assert.True(panel.TryReadCalibrationDraft(out var settings));
        Assert.False(settings.AutoSaveGames);
        Click(panel.GuideNext);
        Assert.True(panel.EngineStep.IsVisible);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            return panel.EngineUpdateText.Text.Contains("Stockfish 19");
        }, TimeSpan.FromSeconds(3)));
        Assert.Equal(panel.UpdateEngineButton.Content, panel.GuideUpdate.Content);
        Assert.Equal(0, server.Requests);
        Click(panel.GuideNext);
        Assert.True(panel.BoardStep.IsVisible);
        panel.GuideSide.SelectedIndex = 1;
        Assert.Equal(1, panel.BoardCombo.SelectedIndex);
        Click(panel.GuideBack);
        Assert.True(panel.EngineStep.IsVisible);
        Click(panel.GuideNext);
        Click(panel.GuideNext);
        Assert.True(panel.DoneStep.IsVisible);
        Assert.Equal("Finish", panel.GuideNext.Content);
        Click(panel.GuideNext);
        Assert.False(panel.Guide.IsVisible);
        Assert.True(panel.Width < 400);
        Assert.True(ConfigStore.Load().SetupDismissed);
        Click(panel.CompactButton);
        panel.Tabs.SelectedItem = panel.SettingsTab;
        panel.UpdateLayout();
        Click(panel.SetupButton);
        Assert.True(panel.WelcomeStep.IsVisible);
        Click(panel.GuideSkip);
        Assert.True(panel.Tabs.IsVisible);
        panel.Close();
        CheckScrollBars();
    }

    private sealed class CoachEngine : IEngineClient
    {
        public TaskCompletionSource Started { get; } = new();
        public TaskCompletionSource Disposed { get; } = new();
        public IReadOnlyList<EngineLine> GetRecommendedMoves(string fen, int moveTimeMs, int n, CancellationToken token) =>
            throw new NotSupportedException();

        public IReadOnlyList<EngineLine> AnalyzeFullStrength(string fen, int moveTimeMs, int n, CancellationToken token)
        {
            Started.TrySetResult();
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(3));
            return [new EngineLine("d2d4", 15, null, 10, ["d2d4"])];
        }

        public void Dispose() => Disposed.TrySetResult();
    }

    private static void CheckCoachCancellation(AppConfig config)
    {
        using var folder = new StockfishUpdaterTests.EngineFolder();
        var book = new PracticeBook(Path.Combine(folder.Path, "practice.json"));
        book.SavePuzzles([new PracticePuzzle(GameRecord.StandardStart, "e2e4", "e4", "Position", "", "", 30)]);
        var first = new CoachEngine();
        var second = new CoachEngine();
        var engines = new Queue<CoachEngine>([first, second]);
        var coach = new CoachWindow(book, null, config, new AnswerChecker(config, engines.Dequeue));
        void Check(CoachEngine engine)
        {
            coach.MoveBox.Text = "d4";
            coach.CheckButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(SpinWait.SpinUntil(() => engine.Started.Task.IsCompleted, TimeSpan.FromSeconds(2)));
            Assert.Equal("Checking your move...", coach.Feedback.Text);
            Assert.False(coach.RevealButton.IsEnabled);
            Assert.False(coach.NextButton.IsEnabled);
            Assert.False(coach.CheckButton.IsEnabled);
        }
        Check(first);
        coach.TopicBox.SelectedIndex = 1;
        Assert.True(SpinWait.SpinUntil(() => first.Disposed.Task.IsCompleted, TimeSpan.FromSeconds(2)));
        coach.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(coach.CheckButton.IsEnabled);
        Check(second);
        coach.Close();
        Assert.True(SpinWait.SpinUntil(() => second.Disposed.Task.IsCompleted, TimeSpan.FromSeconds(2)));
        coach.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Empty(book.Topics());
    }

    private static void CheckScrollBars()
    {
        var viewer = new ScrollViewer
        {
            Content = new Border { Width = 500, Height = 500 },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        viewer.Measure(new Size(100, 100));
        viewer.Arrange(new Rect(0, 0, 100, 100));
        foreach (bool vertical in new[] { true, false })
        {
            string name = vertical ? "PART_VerticalScrollBar" : "PART_HorizontalScrollBar";
            var bar = Assert.IsType<ScrollBar>(viewer.Template.FindName(name, viewer));
            Assert.Equal(13, vertical ? bar.Width : bar.Height);
            var track = Assert.IsType<Track>(bar.Template.FindName("PART_Track", bar));
            Assert.Equal(vertical, track.IsDirectionReversed);
            Assert.Same(vertical ? ScrollBar.PageUpCommand : ScrollBar.PageLeftCommand, track.DecreaseRepeatButton.Command);
            Assert.Same(vertical ? ScrollBar.PageDownCommand : ScrollBar.PageRightCommand, track.IncreaseRepeatButton.Command);
            Assert.NotNull(track.Thumb.Template.FindName("Grip", track.Thumb));
        }
    }

    private static void CheckSideControls(ControlPanel panel, AppConfig config, ArrowOverlay overlay)
    {
        static AppConfig ReadConfig(object target, string name) => (AppConfig)target.GetType()
            .GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(target)!;
        void CheckSide(BoardOrientation orientation)
        {
            Assert.True(panel.TryReadCalibrationDraft(out var draft));
            Assert.True(draft.AutoDetectSide);
            Assert.Equal(orientation, draft.BoardOrientation);
            Assert.Equal(orientation.BottomColor(), draft.PlayerColor);
            Assert.Equal(draft.PlayerColor, draft.InitialSideToMove);
            Assert.Equal(orientation, ReadConfig(panel, "_config").BoardOrientation);
            Assert.Equal(orientation, ReadConfig(overlay, "_config").BoardOrientation);
            Assert.Equal(BoardOrientation.WhiteBottom, ReadConfig(panel, "_savedConfig").BoardOrientation);
        }
        void Click() => panel.SwitchSideButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void WaitForStatus(string status) => Assert.True(SpinWait.SpinUntil(() =>
        {
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            return panel.StatusLog.Text.Contains(status);
        }, TimeSpan.FromSeconds(3)));

        Assert.False(panel.AutoSideCheck.IsChecked);
        Assert.Equal("Detect my side", panel.AutoSideCheck.Content);
        Assert.Equal("Switch side", panel.SwitchSideButton.Content);
        panel.AutoSideCheck.IsChecked = true;
        Click();
        CheckSide(BoardOrientation.BlackBottom);
        Click();
        CheckSide(BoardOrientation.WhiteBottom);
        using var board = BoardOrientationReaderTests.Board(BoardOrientation.BlackBottom);
        var source = AnalysisControllerTests.SideController(config with { AutoDetectSide = true },
            new HintPresenter(overlay), board);
        panel.StartController(source);
        try
        {
            WaitForStatus("Side detected: Black at the bottom.");
            CheckSide(BoardOrientation.BlackBottom);
            panel.StatusLog.Clear();
            Click();
            WaitForStatus("Side: White at the bottom.");
            CheckSide(BoardOrientation.WhiteBottom);
        }
        finally
        {
            panel.ShutdownController();
            panel.AutoSideCheck.IsChecked = false;
        }
    }

    private static void CheckEngineUpdate(ControlPanel panel)
    {
        using var folder = new StockfishUpdaterTests.EngineFolder();
        var server = new StockfishUpdaterTests.Server("sf_20");
        panel.Updater = folder.Updater(server, "Stockfish 19");
        panel.Tabs.SelectedItem = panel.SettingsTab;
        panel.UpdateLayout();
        void Click()
        {
            panel.UpdateEngineButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(panel.UpdateEngineButton.IsEnabled);
            var limit = System.Diagnostics.Stopwatch.StartNew();
            while (!panel.UpdateEngineButton.IsEnabled && limit.Elapsed < TimeSpan.FromSeconds(5))
                panel.Dispatcher.Invoke(() => Thread.Sleep(5), DispatcherPriority.ApplicationIdle);
            Assert.True(panel.UpdateEngineButton.IsEnabled);
        }

        Assert.Equal("Check for Stockfish updates", panel.UpdateEngineButton.Content);
        Assert.Equal(0, server.Requests);
        Click();
        Assert.Equal("Stockfish 20 is available. Installed: Stockfish 19.", panel.EngineUpdateText.Text);
        Assert.StartsWith("Install Stockfish 20", (string)panel.UpdateEngineButton.Content);
        Assert.Equal("old engine", folder.Engine);
        Click();
        Assert.Equal("Stockfish 20 installed.", panel.EngineUpdateText.Text);
        Assert.Equal("Check for Stockfish updates", panel.UpdateEngineButton.Content);
        Assert.Equal("Stockfish 20", folder.Engine);
        server.Fail = true;
        Click();
        Assert.StartsWith("Update failed. Your engine was not changed.", panel.EngineUpdateText.Text);
    }

    private static void CheckControllerHandoff(ControlPanel panel, AppConfig config, ArrowOverlay overlay)
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var source = new AnalysisController(config, new HintPresenter(overlay), visionFactory: () =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(1));
            throw new OperationCanceledException();
        });
        panel.StartController(source);
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(2)));
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            panel.FenBox.Text = "bad";
            panel.AnalyzeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(panel.AnalyzeButton.IsEnabled); // Still awaiting the worker, UI thread returned.
        }
        finally { release.Set(); }
        Assert.True(SpinWait.SpinUntil(() =>
        {
            panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            return panel.AnalyzeButton.IsEnabled;
        }, TimeSpan.FromSeconds(2)));
        panel.OnControllerStatusChanged(source, "Running");
        panel.OnControllerDebugUpdated(source, StaleDebug);
        panel.OnGameSaveFailed(source, "stale save error");
        panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.DoesNotContain("stale save error", panel.StatusLog.Text);
        Assert.Equal("Invalid FEN", panel.Notice.Text);
        Assert.Equal("Stopped", panel.CurrentStatusText.Text);
        Assert.Empty(panel.ActiveProfileText.Text);
        Assert.Equal("-", panel.LowSquaresText.Text);
        Assert.DoesNotContain("Not running", panel.StatusLog.Text);
    }

    private static readonly DebugInfo StaleDebug = DebugInfo.Error("Old", "old") with
    {
        ProfileName = "Old profile", LowConfidenceSquares = ["a1"]
    };

    private static void CheckFatalStatus(ControlPanel panel, AppConfig config, ArrowOverlay overlay)
    {
        using var stopped = new ManualResetEventSlim();
        var source = new AnalysisController(config, new HintPresenter(overlay),
            visionFactory: () => throw new InvalidOperationException("vision failed"));
        panel.ActiveProfileText.Text = "Matching with Old";
        source.StatusChanged += status => { if (status == "Stopped") stopped.Set(); };
        panel.StartController(source);
        Assert.True(stopped.Wait(TimeSpan.FromSeconds(2)));
        panel.OnControllerDebugUpdated(source, StaleDebug);
        panel.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(panel.CurrentStatusText.IsVisible);
        Assert.Equal("Stopped: vision failed", panel.CurrentStatusText.Text);
        Assert.Equal("", panel.ActiveProfileText.Text);
        Assert.Equal("-", panel.LowSquaresText.Text);
        Ui.Apply(UiLanguage.Turkish, UiTheme.Dark);
        panel.RefreshAppearance(false);
        Assert.Equal("Durduruldu: vision failed", panel.CurrentStatusText.Text);
        panel.ShutdownController();
        Assert.Equal("Durduruldu", panel.CurrentStatusText.Text);
        panel.Close();
    }
}
