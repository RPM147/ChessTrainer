using System.Diagnostics;
using System.Windows;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;
using static ChessTrainer.App.Panel.Ui;

namespace ChessTrainer.App.Panel;

public partial class ControlPanel
{
    private static readonly Version AppVersion = new(typeof(ControlPanel).Assembly.GetName().Version!.ToString(3));
    private AppRelease? _appUpdate;
    private Func<string> _appText = () => "";

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(ConfigStore.DataDir);
            Process.Start(new ProcessStartInfo(ConfigStore.DataDir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendStatus(T($"Could not open folder. {ex.Message}", $"Klasör açılamadı. {ex.Message}"));
        }
    }

    private async void UpdateApp_Click(object sender, RoutedEventArgs e)
    {
        UpdateAppButton.IsEnabled = false;
        try
        {
            if (_appUpdate is not null)
            {
                Process.Start(new ProcessStartInfo(_appUpdate.Page.AbsoluteUri) { UseShellExecute = true });
                return;
            }
            _appText = () => T("Checking…", "Denetleniyor…");
            RenderUpdate();
            _appUpdate = await AppRelease.CheckAsync(AppVersion, _updateCancellation.Token);
            _appText = () => _appUpdate is null
                ? T("ChessTrainer is up to date.", "ChessTrainer güncel.")
                : T($"ChessTrainer {_appUpdate.Version} is available.", $"ChessTrainer {_appUpdate.Version} çıktı.");
        }
        catch (OperationCanceledException) when (_updateCancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _appText = () => T($"Update check failed. {ex.Message}", $"Güncelleme denetlenemedi. {ex.Message}");
        }
        finally
        {
            UpdateAppButton.IsEnabled = true;
            RenderUpdate();
        }
    }

    private readonly CancellationTokenSource _updateCancellation = new();
    private StockfishRelease? _update;
    private Func<string> _updateText = () => "";
    private bool _updating;

    internal StockfishUpdater Updater { get; set; } = new();

    // The first click checks. The button then names the new version, and a second click installs it.
    private async void UpdateEngine_Click(object sender, RoutedEventArgs e) => await CheckOrInstallEngineAsync();

    internal async Task CheckOrInstallEngineAsync()
    {
        if (_updating)
            return;
        _updating = true;
        var token = _updateCancellation.Token;
        try
        {
            if (_update is { } release)
            {
                ShowUpdate(() => T($"Downloading {release.Name}…", $"{release.Name} indiriliyor…"));
                var progress = new Progress<double>(done =>
                {
                    if (_updating)
                        ShowUpdate(() => done < 1
                            ? T($"Downloading {release.Name} · {done:P0}", $"{release.Name} indiriliyor · %{done * 100:0}")
                            : T($"Verifying {release.Name}…", $"{release.Name} doğrulanıyor…"));
                });
                await Updater.InstallAsync(release, progress, token);
                _update = null;
                _updating = false;
                bool running = _controller?.IsRunning == true;
                ShowUpdate(() => T($"{release.Name} installed.", $"{release.Name} kuruldu.")
                    + (running ? T(" Stop and start tracking to use it.", " Kullanmak için takibi durdurup yeniden başlat.") : ""));
                return;
            }

            ShowUpdate(() => T("Checking…", "Denetleniyor…"));
            var check = await Updater.CheckAsync(token);
            _update = check.Update;
            _updating = false;
            ShowUpdate(() => (check.Installed, check.Update) switch
            {
                (null, _) => T($"No engine installed. Latest version: {check.Latest}.",
                    $"Yüklü motor yok. Son sürüm: {check.Latest}."),
                (_, null) => T($"{check.Installed} is installed. Latest stable version: {check.Latest}.",
                    $"Yüklü sürüm: {check.Installed}. Son kararlı sürüm: {check.Latest}. Güncelleme gerekmiyor."),
                _ => T($"{check.Latest} is available. Installed: {check.Installed}.",
                    $"{check.Latest} yayınlandı. Yüklü sürüm: {check.Installed}.")
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _updating = false;
            ShowUpdate(() => T($"Update failed. Your engine was not changed. {ex.Message}",
                $"Güncelleme yapılamadı. Motorun değişmedi. {ex.Message}"));
        }
        finally
        {
            _updating = false;
        }
    }

    private void ShowUpdate(Func<string> text)
    {
        _updateText = text;
        RenderUpdate();
    }

    private void RenderUpdate()
    {
        VersionText.Text = $"ChessTrainer {AppVersion}";
        UpdateAppButton.Content = _appUpdate is null
            ? T("Check for ChessTrainer updates", "ChessTrainer güncellemesini denetle")
            : T("Open download page", "İndirme sayfasını aç");
        AppUpdateText.Text = _appText();
        EngineUpdateText.Text = _updateText();
        EngineUpdateText.Visibility = EngineUpdateText.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateEngineButton.IsEnabled = !_updating;
        UpdateEngineButton.Content = _update is { } release
            ? T($"Install {release.Name} ({release.Size / 1048576.0:0} MB)", $"{release.Name} sürümünü kur ({release.Size / 1048576.0:0} MB)")
            : T("Check for Stockfish updates", "Stockfish güncellemesini denetle");
    }
}
