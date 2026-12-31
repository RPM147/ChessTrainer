using System.Windows;
using static ChessTrainer.App.Panel.Ui;
using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App.Panel;

public partial class ControlPanel
{
    private Action<MoveReview?>? _reviewHandler;
    private MoveReview? _lastReview;
    private bool _betterRevealed;

    private void OnReviewChanged(AnalysisController source, MoveReview? review)
    {
        Dispatcher.BeginInvoke(() =>
        {
            // A queued result must not restore an old session or reveal an
            // answer after the user changes the training settings.
            if (source == _controller
                && ReadSelectedEnum<PlayerColor>(PlayerCombo) == _config.PlayerColor
                && ReadSelectedEnum<HintMode>(HintModeCombo) == _config.HintMode)
                ShowReview(review);
        });
    }

    private void ShowReview(MoveReview? review)
    {
        bool sameAttempt = review is { TakenBack: true } && _lastReview?.Move == review.Move;
        _betterRevealed = review is not null
            && (_config.HintMode == HintMode.Arrows || (sameAttempt && _betterRevealed));
        _lastReview = review;

        ReviewGrade.Text = Translate(review?.Grade);
        ReviewGrade.SetResourceReference(ForegroundProperty, review?.Grade switch
        {
            "Best" or "Excellent" or "Good" => "Accent",
            "Inaccuracy" or "Mistake" or "Blunder" => "Warning",
            _ => "Ink"
        });
        ReviewMove.Text = review is null ? "" : review.San + (review.TakenBack ? T(" (taken back)", " (geri alındı)") : "");
        string side = Translate(ReadSelectedEnum<PlayerColor>(PlayerCombo).ToString());
        ReviewSummary.Text = review is null
            ? T($"No move by {side} yet.", $"{side} henüz hamle yapmadı.")
            : T($"Win chance {review.WinChanceBefore:0}% → {review.WinChanceAfter:0}%    Played {review.PlayedScore}",
                $"Kazanma olasılığı %{review.WinChanceBefore:0} → %{review.WinChanceAfter:0}    Oynanan {review.PlayedScore}");
        UpdateBetterMove();
    }

    private void BetterMove_Click(object sender, RoutedEventArgs e) => RevealBetterMove();

    private void RevealBetterMove()
    {
        if (_lastReview?.BetterSan is null)
            return;

        _betterRevealed = true;
        UpdateBetterMove();
    }

    private void UpdateBetterMove()
    {
        bool available = _lastReview?.BetterSan is not null;
        BetterButton.Visibility = available && !_betterRevealed ? Visibility.Visible : Visibility.Collapsed;
        if (_betterRevealed && _lastReview is { BetterSan: not null } review)
        {
            BetterText.Text = $"{T("Better move", "Daha iyi hamle")} {review.BetterSan}  {review.BestScore}    {Translate(review.Note)}".TrimEnd();
            BetterLine.Text = review.BetterLine;
            BetterText.Visibility = BetterLine.Visibility = Visibility.Visible;
        }
        else
        {
            BetterText.Text = BetterLine.Text = "";
            BetterText.Visibility = BetterLine.Visibility = Visibility.Collapsed;
        }
    }
}
