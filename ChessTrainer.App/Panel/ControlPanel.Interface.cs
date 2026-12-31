using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Config;
using static ChessTrainer.App.Panel.Ui;

namespace ChessTrainer.App.Panel;

public partial class ControlPanel
{
    private bool _ready;
    private AppConfig _savedConfig;
    private double _normalWidth = 990, _normalHeight = 800;
    private HintView? _lastHint;
    private string _sessionStatus = "Stopped";

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_ready)
            ChangeAppearance(_config with { Language = ReadSelectedEnum<UiLanguage>(LanguageBox) });
    }

    private void Theme_Click(object sender, RoutedEventArgs e) =>
        ChangeAppearance(_config with { Theme = Dark ? UiTheme.Light : UiTheme.Dark });

    private void Compact_Click(object sender, RoutedEventArgs e) =>
        ChangeAppearance(_config with { CompactMode = !_config.CompactMode });

    private void Pin_Click(object sender, RoutedEventArgs e) =>
        ChangeAppearance(_config with { AlwaysOnTop = !_config.AlwaysOnTop });

    private void ChangeAppearance(AppConfig next)
    {
        bool resize = next.CompactMode != _config.CompactMode;
        string? error = null;
        try
        {
            // Never commit unfinished edits or session-only relocation coordinates here.
            var saved = _savedConfig with
            {
                Language = next.Language, Theme = next.Theme, CompactMode = next.CompactMode, AlwaysOnTop = next.AlwaysOnTop
            };
            ConfigStore.Save(saved);
            _savedConfig = saved;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
        }
        _config = next;
        Ui.Apply(next.Language, next.Theme);
        RefreshAppearance(resize);
        if (error is not null)
            AppendStatus(T("Appearance is temporary. ", "Görünüm geçici. ") + error);
    }

    internal void RefreshAppearance(bool resize)
    {
        bool compact = _config.CompactMode && !GuideOpen;
        CompactButton.Visibility = GuideOpen ? Visibility.Collapsed : Visibility.Visible;
        if (GuideOpen)
            RenderGuide();
        CompactButton.SetResourceReference(ContentProperty, compact ? "L.Expand" : "L.Compact");
        Topmost = _config.AlwaysOnTop;
        string pinLabel = Topmost ? "L.Unpin" : "L.Pin";
        PinButton.SetResourceReference(ToolTipProperty, pinLabel);
        PinButton.SetResourceReference(System.Windows.Automation.AutomationProperties.NameProperty, pinLabel);
        PinButton.SetResourceReference(StyleProperty, Topmost ? "Primary" : typeof(Button));
        ThemeButton.Content = Dark ? T("☀  Light", "☀  Açık") : T("☾  Dark", "☾  Koyu");
        HistoryButton.SetResourceReference(ContentProperty, _controller?.IsRunning == true ? "L.StopReview" : "L.History");
        CurrentStatusText.Text = Translate(_sessionStatus);
        Notice.Text = StandingNotice;
        ShowActiveProfile(_activeProfile);
        PerformanceText.Text = FormatTelemetry(_telemetry);
        bool revealed = _betterRevealed;
        ShowReview(_lastReview);
        _betterRevealed = revealed;
        UpdateBetterMove();
        RenderStudy();
        RenderUpdate();
        UpdateHotkeyTips();

        if (!resize)
            return;

        WindowState = WindowState.Normal;
        if (compact)
        {
            _normalWidth = Width;
            _normalHeight = Height;
            Tabs.SelectedItem = LiveTab;
        }

        Tabs.Tag = compact ? "compact" : null;
        Appearance.Visibility = LiveSetup.Visibility = SettingsTab.Visibility = StudyTab.Visibility =
            DebugTab.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        MinWidth = compact ? 345 : 800;
        MinHeight = compact ? 380 : 600;
        Width = Math.Min(compact ? 388 : _normalWidth, SystemParameters.WorkArea.Width);
        Height = Math.Min(compact ? 585 : _normalHeight, SystemParameters.WorkArea.Height);
        if (IsVisible)
        {
            var area = SystemParameters.WorkArea;
            Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width));
            Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
            UpdateLayout();
            if (_controller?.IsRunning == true)
                MoveOffBoard(_config.BoardRegion);
        }
    }

    private void AdoptSettings(AppConfig next)
    {
        bool rebind = _config.HotkeyHint != next.HotkeyHint || _config.HotkeyHide != next.HotkeyHide ||
            _config.HotkeyBetterMove != next.HotkeyBetterMove || _config.HotkeyStartStop != next.HotkeyStartStop;
        _savedConfig = _config = next;
        if (rebind && _source is not null)
        {
            UnregisterHotkeys();
            RegisterHotkeys();
        }
    }

    private static int ReadRange(TextBox box, string name, int min, int max)
    {
        if (int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) &&
            value >= min && value <= max)
            return value;
        throw new FormatException(T($"{name} must be between {min} and {max}.", $"{name} {min} ile {max} arasında olmalı."));
    }

    private double ReadConfidence()
    {
        if (double.TryParse(ConfidenceBox.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out double value) && value is >= 0 and <= 1)
            return value;
        throw new FormatException(T("Confidence must be between 0 and 1.", "Güven 0 ile 1 arasında olmalı."));
    }

    private readonly StudyBoard _study = new();
    private bool _studyFlipped;
    private string? _origin;

    private static string EditedFenNotice =>
        T("Load the edited FEN before moving.", "Hamle yapmadan önce düzenlenen FEN'i yükle.");

    private void ChooseStudySquare(string square)
    {
        if (_busy)
            return;
        if (NormalizeFenInput(FenBox.Text.Trim()) != _study.Fen)
        {
            Notice.Text = EditedFenNotice;
            return;
        }
        var legal = _study.LegalMoves();
        if (_origin is not null)
        {
            string move = _origin + square;
            if (legal.Any(m => m.Length == 5 && m.StartsWith(move, StringComparison.Ordinal)))
                move += ((ComboBoxItem)StudyPromotion.SelectedItem).Tag;
            if (_study.Play(move))
            {
                SyncStudy();
                return;
            }
        }
        _origin = _origin != square && legal.Any(m => m.StartsWith(square, StringComparison.Ordinal)) ? square : null;
        RenderStudy();
    }

    private void RenderStudy()
    {
        var fields = _study.Fen.Split(' ');
        string turn = fields[1] == "w" ? T("White to move", "Hamle beyazda") : T("Black to move", "Hamle siyahta");
        StudyTurn.Text = GameLogicStatusOrTurn() + (_study.LastSan is null ? "" : $"   ·   {_study.LastSan}");
        UndoButton.IsEnabled = _study.CanUndo;
        RedoButton.IsEnabled = _study.CanRedo;
        var targets = _origin is null ? null : _study.LegalMoves().Where(m => m[..2] == _origin)
            .Select(m => m[2..4]).ToHashSet();
        BoardDiagram.Draw(StudySquares, fields[0], _studyFlipped, _study.LastMove, ChooseStudySquare, _origin, targets);

        string GameLogicStatusOrTurn() => _study.Result switch
        {
            "1/2-1/2" => T("Stalemate", "Pat"),
            "*" => turn,
            _ => T("Checkmate", "Mat")
        };
    }

    private void SyncStudy()
    {
        _origin = null;
        if (_boardStudy is not null)
            ResetHints();
        if (Notice.Text == EditedFenNotice)
            Notice.Text = "";
        FenBox.Text = _study.Fen;
        StudyResultBox.Clear();
        RenderStudy();
    }

    private bool LoadStudy(string input)
    {
        string fen = NormalizeFenInput(input.Trim());
        if (_study.Fen != fen && !_study.Load(fen))
        {
            StudyResultBox.Text = T("Invalid FEN", "Geçersiz FEN");
            AppendStatus(StudyResultBox.Text);
            return false;
        }
        SyncStudy();
        return true;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) { _study.Undo(); SyncStudy(); }
    private void Redo_Click(object sender, RoutedEventArgs e) { _study.Redo(); SyncStudy(); }
    private void FlipStudy_Click(object sender, RoutedEventArgs e) { _studyFlipped = !_studyFlipped; RenderStudy(); }
    private void LoadStudy_Click(object sender, RoutedEventArgs e) => LoadStudy(FenBox.Text);
    private void ResetStudy_Click(object sender, RoutedEventArgs e) { _study.Load("startpos"); SyncStudy(); }
}
