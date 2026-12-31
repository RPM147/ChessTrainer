using System.IO;
using System.Windows;
using System.Windows.Threading;
using ChessTrainer.App.Overlay;
using ChessTrainer.App.Panel;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App;

public partial class App : Application
{
    private ArrowOverlay? _overlay;
    private ControlPanel? _controlPanel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // FIX Phase 1.3: last-resort handlers so unexpected errors leave a
        // trace in error.log instead of killing the app silently.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        bool migrated = ConfigStore.InitializeData();
        var config = ConfigStore.Load();
        _overlay = new ArrowOverlay(config);
        _controlPanel = new ControlPanel(_overlay, config);
        MainWindow = _controlPanel;
        // Closing the control panel must shut the whole app down; otherwise the
        // transparent, click-through overlay keeps the process alive invisibly.
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        _overlay.Show();
        _controlPanel.Show();
        if (!migrated)
            MessageBox.Show(_controlPanel, Ui.T(
                "Could not copy your data. Using the app folder for this session. ChessTrainer will retry at next start.",
                "Verilerin kopyalanamadı. Bu oturumda uygulama klasörü kullanılacak. Sonraki açılışta tekrar denenecek."),
                "ChessTrainer", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controlPanel?.ShutdownController();
        _overlay?.Close();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogUnhandledException("UI", e.Exception);
        MessageBox.Show(
            Ui.T($"Unexpected error: {e.Exception.Message}\n\nDetails were written to error.log in the data folder.",
                $"Beklenmeyen hata: {e.Exception.Message}\n\nAyrıntılar için veri klasöründeki error.log dosyasına bak."),
            "ChessTrainer",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogUnhandledException("Task", e.Exception);
        e.SetObserved();
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
            LogUnhandledException("Domain", exception);
    }

    private static void LogUnhandledException(string source, Exception exception)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(ConfigStore.DataDir, "error.log"),
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}] {source}: {exception}{Environment.NewLine}");
        }
        catch
        {
            // The handler of last resort must never throw.
        }
    }
}
