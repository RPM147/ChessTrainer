using static ChessTrainer.App.Panel.Ui;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Coaching;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App.Panel;

internal sealed class PracticeRound
{
    private readonly HashSet<string> _offered = [];

    public void Reset() => _offered.Clear();

    public PracticeCard? Next(IReadOnlyList<PracticeCard> queue)
    {
        foreach (var card in queue)
            if (_offered.Add(card.Puzzle.Key))
                return card;

        Reset();
        if (queue.Count == 0)
            return null;
        _offered.Add(queue[0].Puzzle.Key);
        return queue[0];
    }
}

public partial class CoachWindow : Window
{
    private readonly PracticeBook _book;
    private readonly IReadOnlyList<PositionReview>? _report;
    private IReadOnlyList<PracticePuzzle> _puzzles = [];
    private readonly PracticeRound _round = new();
    private PracticePuzzle? _current;
    private string? _origin;
    private bool _answered;
    private readonly AnswerChecker _checker;
    private CancellationTokenSource? _checking;

    internal CoachWindow(PracticeBook book, IReadOnlyList<PositionReview>? report, AppConfig config,
        AnswerChecker? checker = null)
    {
        _checker = checker ?? new AnswerChecker(config);
        Closed += (_, _) =>
        {
            CancelCheck();
            _ = Task.Run(_checker.Dispose);
        };
        _book = book;
        _report = report;
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        WhiteOption.IsEnabled = BlackOption.IsEnabled = report is not null;
        SourceBox.SelectedIndex = report is null ? 2 : config.PlayerColor == PlayerColor.White ? 0 : 1;
    }

    private void Source_Changed(object sender, SelectionChangedEventArgs e)
    {
        var game = SourceBox.SelectedIndex == 2 || _report is null
            ? null : GameCoach.ForPlayer(_report, SourceBox.SelectedIndex == 0 ? 'w' : 'b');
        _puzzles = game?.Puzzles ?? _book.Saved;
        StatsPanel.Visibility = game is null ? Visibility.Collapsed : Visibility.Visible;
        PhaseRows.ItemsSource = game?.Stats.Select(s => new
        {
            Phase = Translate(s.Phase.ToString()), s.Graded, s.Errors, s.MissedMates, s.MeanLoss
        });
        // WPF can preserve "All topics" when replacing the list. Force the
        // selection event so the previous side's puzzle never stays visible.
        TopicBox.SelectedIndex = -1;
        TopicBox.ItemsSource = _puzzles.Select(p => Translate(p.Topic)).Distinct().Order().Prepend(T("All topics", "Tüm konular")).ToArray();
        TopicBox.SelectedIndex = 0;
    }

    private void ShowStorage()
    {
        SavedOption.Content = T($"Saved puzzles ({_book.Saved.Count})", $"Kayıtlı bulmacalar ({_book.Saved.Count})");
        bool unsaved = _puzzles.Any(puzzle => !_book.IsSaved(puzzle));
        SaveButton.IsEnabled = _book.CanSave && unsaved;
        StorageStatus.Text = !_book.CanSave ? T("Could not read practice.json. Your file is unchanged. Practice is session-only.", "practice.json okunamadı. Dosyaya dokunulmadı. İlerleme yalnızca bu oturumda tutulacak.")
            : unsaved ? T("Save puzzles keeps this side’s positions, answers and progress on this PC. Unsaved attempts last until exit.", "Bulmacaları kaydet ile bu tarafın konumlarını, yanıtlarını ve ilerlemeni bilgisayara kaydedebilirsin. Kaydetmediğin denemeler çıkışta silinir.")
            : T("Progress on saved puzzles is stored in practice.json on this PC.", "Kayıtlı bulmacalardaki ilerlemen bu bilgisayardaki practice.json dosyasında tutulur.");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _book.SavePuzzles(_puzzles);
            ShowStorage();
            StorageStatus.Text = T("Puzzles saved. Open Coach → Saved puzzles to review them later.", "Bulmacalar kaydedildi. Tekrar için Antrenör → Kayıtlı bulmacalar bölümünü aç.");
        }
        catch (Exception ex)
        {
            StorageStatus.Text = T($"Could not save puzzles. {ex.Message}", $"Bulmacalar kaydedilemedi. {ex.Message}");
        }
    }

    private void Topic_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (TopicBox.SelectedIndex >= 0)
        {
            _round.Reset();
            StartPuzzle();
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e) => StartPuzzle();

    private IReadOnlyList<PracticeCard> Queue(DateTimeOffset now) =>
        _book.Queue(_puzzles.Where(p => TopicBox.SelectedIndex == 0 || Translate(p.Topic) == (string)TopicBox.SelectedItem), now);

    private void ShowProgress(IReadOnlyList<PracticeCard> queue, DateTimeOffset now)
    {
        string unit = queue.Count == 1 ? "puzzle" : "puzzles";
        QueueText.Text = T($"{queue.Count(c => c.Due <= now)} due   ·   {queue.Count} {unit}", $"{queue.Count(c => c.Due <= now)} tekrar zamanı geldi   ·   {queue.Count} bulmaca");
        var scores = _book.Topics();
        TopicResults.Text = scores.Count == 0 ? T("No attempts yet.", "Henüz deneme yok.") : string.Join("\n",
            scores.Select(t => $"{Translate(t.Topic)}    {t.Correct} / {t.Attempts}"));
    }

    private void CancelCheck()
    {
        _checking?.Cancel();
        _checking = null;
    }

    private void StartPuzzle()
    {
        CancelCheck();
        Promotion.IsEnabled = true;
        ShowStorage();
        var now = DateTimeOffset.UtcNow;
        var queue = Queue(now);
        ShowProgress(queue, now);
        var card = _round.Next(queue);
        _current = card?.Puzzle;
        _origin = null;
        _answered = false;
        MoveBox.Clear();
        Line.Text = Reason.Text = Schedule.Text = "";
        Promotion.Visibility = Visibility.Collapsed;
        InfoScroll.ScrollToTop();
        bool active = _current is not null;
        Empty.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        CheckButton.IsEnabled = RevealButton.IsEnabled = MoveBox.IsEnabled = active;
        NextButton.IsEnabled = queue.Count > 1;
        NextButton.Content = T("Skip", "Atla");
        if (_current is null)
        {
            Board.Children.Clear();
            TurnText.Text = T("Practice", "Alıştırma");
            Feedback.Text = T("No puzzles in this set", "Bu grupta bulmaca yok");
            EmptyText.Text = SourceBox.SelectedIndex == 2
                ? T("Analyze a game, open Coach and use Save puzzles to build your review set.", "Bir oyunu analiz et, Antrenör bölümünü aç ve Bulmacaları kaydet düğmesini kullan.")
                : T("No graded errors or missed mates for this side. Try another side or game.", "Bu taraf için hata veya kaçan mat bulunamadı. Diğer tarafı ya da başka bir oyunu dene.");
            return;
        }

        TurnText.Text = _current.Fen.Split(' ')[1] == "w" ? T("White to move", "Hamle beyazda") : T("Black to move", "Hamle siyahta");
        Feedback.Text = T("Find the recommended move", "Önerilen hamleyi bul");
        Reason.Text = T("Find the recommended move or an immediate mate. Stockfish also accepts equally good moves. Keep a forced mate if there is one.", "Önerilen hamleyi veya tek hamlede matı bul. Stockfish eşdeğer hamleleri de kabul eder. Zorunlu mat varsa kaçırma.");
        Schedule.Text = card!.Due > now ? T($"Early practice · due {card.Due.LocalDateTime:g}", $"Erken çalışma · tekrar {card.Due.LocalDateTime:g}") : T("Ready for review", "Tekrar zamanı geldi");
        Draw();
        MoveBox.Focus();
    }

    private void Draw()
    {
        string[] fields = _current!.Fen.Split(' ');
        BoardDiagram.Draw(Board, fields[0], fields[1] == "b", _answered ? _current.Solution : null,
            _answered ? null : ChooseSquare, _origin);
    }

    private void ChooseSquare(string name)
    {
        if (_answered || _checking is not null || _current is null)
            return;
        var fields = _current.Fen.Split(' ');
        var pieces = GameLogic.PlacementToSquares(fields[0]);
        Promotion.Visibility = Visibility.Collapsed;
        if (pieces[name] is char piece && char.IsUpper(piece) == (fields[1] == "w"))
        {
            _origin = _origin == name ? null : name;
            MoveBox.Text = _origin ?? "";
        }
        else if (_origin is not null)
        {
            MoveBox.Text = _origin + name;
            if (pieces[_origin] is 'P' or 'p' && name[1] is '1' or '8')
            {
                Promotion.SelectedIndex = 0;
                Promotion.Visibility = Visibility.Visible;
                MoveBox.Text += "q";
            }
            _origin = null;
            MoveBox.Focus();
            MoveBox.CaretIndex = MoveBox.Text.Length;
        }
        Draw();
    }

    private void Promotion_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Promotion.Visibility == Visibility.Visible && MoveBox?.Text.Length == 5 && Promotion.SelectedIndex >= 0)
            MoveBox.Text = MoveBox.Text[..4] + "qrbn"[Promotion.SelectedIndex];
    }

    private void Move_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Submit(false);
        }
    }

    private void Check_Click(object sender, RoutedEventArgs e) => Submit(false);
    private void Reveal_Click(object sender, RoutedEventArgs e) => Submit(true);

    private async void Submit(bool reveal)
    {
        if (_current is not { } puzzle || _answered || _checking is not null)
            return;
        var result = Answer.Different;
        if (!reveal)
        {
            using var owner = new CancellationTokenSource();
            _checking = owner;
            try
            {
                var check = _checker.CheckAsync(puzzle, MoveBox.Text, owner.Token);
                if (!check.IsCompleted)
                {
                    Feedback.Text = T("Checking your move...", "Hamlen kontrol ediliyor...");
                    InfoScroll.ScrollToTop();
                    CheckButton.IsEnabled = RevealButton.IsEnabled = MoveBox.IsEnabled =
                        NextButton.IsEnabled = SaveButton.IsEnabled = Promotion.IsEnabled = false;
                }
                result = await check;
                if (_checking != owner || _current != puzzle)
                    return;
            }
            catch (OperationCanceledException) when (owner.IsCancellationRequested) { return; }
            finally
            {
                if (_checking == owner)
                {
                    _checking = null;
                    SaveButton.IsEnabled = _book.CanSave && _puzzles.Any(p => !_book.IsSaved(p));
                }
            }
        }
        if (result == Answer.Illegal)
        {
            Feedback.Text = T("That move is not legal here", "Bu konumda bu hamle yapılamaz");
            Reason.Text = T("Try another move. No attempt was recorded.", "Başka bir hamle dene. Deneme kaydedilmedi.");
            MoveBox.SelectAll();
            MoveBox.Focus();
            return;
        }

        _answered = true;
        _origin = null;
        var now = DateTimeOffset.UtcNow;
        bool solved = result is Answer.Correct or Answer.AlternateMate or Answer.Equivalent;
        try
        {
            _book.Record(_current, solved, now);
        }
        catch (Exception ex)
        {
            StorageStatus.Text = T($"Attempt kept in memory. Could not save progress. {ex.Message}", $"Deneme bellekte tutuldu. İlerleme kaydedilemedi. {ex.Message}");
        }
        var queue = Queue(now);
        ShowProgress(queue, now);
        var card = queue.First(c => c.Puzzle.Key == _current.Key);
        Feedback.Text = reveal ? T("Solution", "Çözüm") : result switch
        {
            Answer.Equivalent => T("Correct - as good as the recommended move", "Doğru - önerilen hamle kadar iyi"),
            Answer.Unchecked => T("Different move. Could not check the alternative.", "Farklı hamle. Alternatif kontrol edilemedi."),
            Answer.Correct => T("Correct", "Doğru"),
            Answer.AlternateMate => T("Correct · another checkmate", "Doğru · başka bir mat"),
            _ => T("A different move was recommended", "Başka bir hamle önerildi")
        };
        Feedback.Text += $"   ·   {Translate(_current.Topic)}";
        Reason.Text = Explain(_current.Explanation);
        Line.Text = T($"Recommended line   {_current.Line}", $"Önerilen devam   {_current.Line}");
        Schedule.Text = T($"Next review   {card.Due.LocalDateTime:g}", $"Sonraki tekrar   {card.Due.LocalDateTime:g}");
        CheckButton.IsEnabled = RevealButton.IsEnabled = MoveBox.IsEnabled = false;
        Promotion.Visibility = Visibility.Collapsed;
        NextButton.IsEnabled = true;
        NextButton.Content = queue.Any(c => c.Due <= now) ? T("Next puzzle", "Sonraki bulmaca") : T("Practice early", "Erken çalış");
        Draw();
        InfoScroll.ScrollToTop();
    }
}
