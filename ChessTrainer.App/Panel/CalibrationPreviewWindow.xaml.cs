using System.Windows;
using System.Windows.Media.Imaging;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App.Panel;

public enum CalibrationPreviewAction
{
    Cancel,
    Approve,
    Retry,
    Manual,
}

/// <summary>
/// Shows the auto-detected board crop with its 8x8 grid so the user can verify
/// the detection before anything is written (GUIDE Phase 11). Closing the
/// window counts as Cancel.
/// </summary>
public partial class CalibrationPreviewWindow : Window
{
    public CalibrationPreviewWindow(
        BitmapSource preview,
        string info,
        BoardOrientation orientation,
        PlayerColor player)
    {
        InitializeComponent();
        PreviewImage.Source = preview;
        InfoText.Text = Ui.Translate(info);

        WhiteBottomRadio.IsChecked = orientation == BoardOrientation.WhiteBottom;
        BlackBottomRadio.IsChecked = orientation == BoardOrientation.BlackBottom;
        WhitePlayerRadio.IsChecked = player == PlayerColor.White;
        BlackPlayerRadio.IsChecked = player == PlayerColor.Black;
    }

    public CalibrationPreviewAction Action { get; private set; } = CalibrationPreviewAction.Cancel;

    public BoardOrientation SelectedOrientation =>
        BlackBottomRadio.IsChecked == true ? BoardOrientation.BlackBottom : BoardOrientation.WhiteBottom;

    public PlayerColor SelectedPlayer =>
        BlackPlayerRadio.IsChecked == true ? PlayerColor.Black : PlayerColor.White;

    private void Approve_Click(object sender, RoutedEventArgs e) => Finish(CalibrationPreviewAction.Approve);

    private void Retry_Click(object sender, RoutedEventArgs e) => Finish(CalibrationPreviewAction.Retry);

    private void Manual_Click(object sender, RoutedEventArgs e) => Finish(CalibrationPreviewAction.Manual);

    private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(CalibrationPreviewAction.Cancel);

    private void Finish(CalibrationPreviewAction action)
    {
        Action = action;
        Close();
    }
}
