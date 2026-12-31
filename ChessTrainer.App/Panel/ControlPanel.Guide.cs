using System.IO;
using System.Windows;
using System.Windows.Controls;
using ChessTrainer.Core.Config;
using Microsoft.Win32;
using static ChessTrainer.App.Panel.Ui;

namespace ChessTrainer.App.Panel;

public partial class ControlPanel
{
    private int _step = -1;
    private bool _importing;
    private bool _closeAfterImport;
    private bool GuideOpen => _step >= 0;

    private void Setup_Click(object sender, RoutedEventArgs e) => RunExclusive(async () =>
    {
        await StopAndDetachAsync();
        OpenGuide();
    });

    private void OpenGuide()
    {
        _step = 0;
        ImportResult.Text = GuideResult.Text = "";
        GuideSide.SelectedIndex = BoardCombo.SelectedIndex;
        Tabs.Visibility = Visibility.Collapsed;
        Guide.Visibility = Visibility.Visible;
        RefreshAppearance(_config.CompactMode);
    }

    private void DismissGuide()
    {
        _step = -1;
        Guide.Visibility = Visibility.Collapsed;
        Tabs.Visibility = Visibility.Visible;
        _config = _config with { SetupDismissed = true };
        RefreshAppearance(_config.CompactMode);
        try
        {
            _savedConfig = _savedConfig with { SetupDismissed = true };
            ConfigStore.Save(_savedConfig);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppendStatus(T($"Could not save settings. {ex.Message}", $"Ayarlar kaydedilemedi. {ex.Message}"));
        }
    }

    private void GuideSkip_Click(object sender, RoutedEventArgs e) => DismissGuide();
    private void GuideNext_Click(object sender, RoutedEventArgs e)
    {
        if (_step == 3)
            DismissGuide();
        else
            SetStep(_step + 1);
    }

    private void GuideBack_Click(object sender, RoutedEventArgs e) => SetStep(_step - 1);

    private async void SetStep(int step)
    {
        _step = step;
        RenderGuide();
        if (step != 1 || _updating || EngineUpdateText.Text.Length != 0)
            return;

        try
        {
            var installed = await Updater.InstalledAsync(_updateCancellation.Token);
            if (!_updating && EngineUpdateText.Text.Length == 0)
                ShowUpdate(() => installed is null ? T("No engine installed.", "Yüklü motor yok.")
                    : T($"{installed} is installed.", $"{installed} yüklü."));
        }
        catch (OperationCanceledException) when (_updateCancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!_updating && EngineUpdateText.Text.Length == 0)
                ShowUpdate(() => T($"Could not start Stockfish. {ex.Message}", $"Stockfish başlatılamadı. {ex.Message}"));
        }
    }

    private void RenderGuide()
    {
        FrameworkElement[] steps = [WelcomeStep, EngineStep, BoardStep, DoneStep];
        for (int i = 0; i < steps.Length; i++)
            steps[i].Visibility = i == _step ? Visibility.Visible : Visibility.Collapsed;
        GuideCounter.Text = T($"Setup guide   ·   Step {_step + 1} of 4", $"Kurulum rehberi   ·   Adım {_step + 1} / 4");
        GuideBack.IsEnabled = _step > 0;
        GuideNext.SetResourceReference(ContentProperty, _step == 3 ? "L.Finish" : "L.GuideNext");
        GuideKeys.Text = string.Join("   ·   ", new[]
        {
            (T("Start/stop", "Başlat/durdur"), _config.HotkeyStartStop),
            (T("Hint", "İpucu"), _config.HotkeyHint),
            (T("Hide", "Gizle"), _config.HotkeyHide),
            (T("Better move", "Daha iyi hamle"), _config.HotkeyBetterMove)
        }.Select(pair => $"{pair.Item1}  {(pair.Item2.Length == 0 ? "—" : pair.Item2)}"));
    }

    private void GuideSide_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_step != 2)
            return;
        BoardCombo.SelectedIndex = GuideSide.SelectedIndex;
        SetSelectedEnum(PlayerCombo, ReadSelectedEnum<BoardOrientation>(GuideSide).BottomColor());
    }

    private void ImportOld_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = T("Choose your ChessTrainer 1.0 folder", "ChessTrainer 1.0 klasörünü seç") };
        if (dialog.ShowDialog(this) == true)
            RunExclusive(() => ImportOldAsync(dialog.FolderName));
    }

    internal async Task ImportOldAsync(string folder)
    {
        _importing = true;
        Appearance.IsEnabled = PinButton.IsEnabled = false;
        try
        {
            var settings = await Task.Run(() => ConfigStore.ImportFrom(folder));
            AdoptSettings(settings);
            _ready = false;
            SetSelectedEnum(LanguageBox, settings.Language);
            _ready = true;
            Ui.Apply(settings.Language, settings.Theme);
            LoadConfigIntoControls(settings);
            _studyFlipped = settings.BoardOrientation == BoardOrientation.BlackBottom;
            ResetHints();
            _overlay.ReloadConfig();
            GameWindow.ReloadPractice();
            RefreshAppearance(false);
            ImportResult.Text = T("Imported your data. You can skip the guide or continue.", "Verilerin alındı. Rehberi atlayabilir veya devam edebilirsin.");
        }
        catch (InvalidDataException)
        {
            ImportResult.Text = T("No ChessTrainer 1.0 data here. Choose the old app folder.", "Burada ChessTrainer 1.0 verisi yok. Eski uygulama klasörünü seç.");
        }
        catch (InvalidOperationException)
        {
            ImportResult.Text = T("Import stopped to protect your templates or saved puzzles.", "Şablonların veya kayıtlı bulmacaların korunması için içe aktarma durduruldu.");
        }
        catch (Exception ex)
        {
            ImportResult.Text = T($"Could not import data. {ex.Message}", $"Veriler alınamadı. {ex.Message}");
        }
        finally
        {
            _importing = false;
            Appearance.IsEnabled = PinButton.IsEnabled = true;
            if (_closeAfterImport)
                Close();
        }
    }
}
