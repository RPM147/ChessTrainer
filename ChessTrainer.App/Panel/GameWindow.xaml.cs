using static ChessTrainer.App.Panel.Ui;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ChessTrainer.Core.Analysis;
using ChessTrainer.Core.Chess;
using ChessTrainer.Core.Coaching;
using ChessTrainer.Core.Config;
using ChessTrainer.Core.Engine;
using Microsoft.Win32;
using Microsoft.VisualBasic.FileIO;

namespace ChessTrainer.App.Panel;

internal sealed class SessionGame(string name, GameRecord game)
{
    public GameRecord Game => game;
    public IReadOnlyList<PositionReview>? Analysis { get; set; }
    public override string ToString() => $"{name}   ·   {game.Moves.Count} {T("plies", "yarım hamle")}   ·   {game.Result}";
}

public partial class GameWindow : Window
{
    private readonly List<SessionGame> _games;
    private readonly List<SessionGame> _session;
    private int _unreadable;
    private readonly AppConfig _config;
    private SessionGame? _selected;
    private int _ply;
    private bool _flipped;
    private CancellationTokenSource? _operation;
    private bool _closeRequested;
    private static PracticeBook? _practice;
    internal static void ReloadPractice() => _practice = null;

    public string? StudyFen { get; private set; }

    internal GameWindow(List<SessionGame> games, AppConfig config)
    {
        InitializeComponent();
        _session = games;
        _games = [.. games];
        Loaded += LoadArchive;
        _config = config;
        _flipped = config.BoardOrientation == BoardOrientation.BlackBottom;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Closing += (_, e) =>
        {
            if (_operation is null)
                return;
            e.Cancel = true;
            _closeRequested = true;
            _operation.Cancel();
        };
        Filter.SelectedIndex = 0;
        Games.ItemsSource = _games;
        if (games.Count > 0)
            Games.SelectedIndex = games.Count - 1;
        else
            RefreshControls();
    }

    private void RefreshControls()
    {
        bool idle = _operation is null;
        bool hasGame = _selected is not null;
        EmptyText.Visibility = hasGame ? Visibility.Collapsed : Visibility.Visible;
        Navigation.IsEnabled = hasGame;
        Games.IsEnabled = ImportButton.IsEnabled = idle;
        CoachButton.IsEnabled = idle;
        ExportButton.IsEnabled = StudyButton.IsEnabled = hasGame && idle;
        AnalyzeButton.IsEnabled = hasGame || !idle;
        Filter.IsEnabled = _selected?.Analysis is not null;
        AnalyzeButton.Content = idle ? T("Analyze game", "Oyunu analiz et") : T("Cancel", "İptal");
        Progress.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        DeleteButton.IsEnabled = idle && File.Exists(_selected?.Game.FilePath);
        Status.Text = (hasGame
            ? T($"Full strength · {_config.EngineMoveTimeMs} ms per position.", $"Tam güç · konum başına {_config.EngineMoveTimeMs} ms.")
            : T("No games selected.", "Oyun seçilmedi.")) + Skipped;
    }

    private string Skipped => _unreadable == 0 ? "" :
        T($"   ·   Skipped {_unreadable} unreadable files.", $"   ·   Okunamayan {_unreadable} dosya atlandı.");

    private async void LoadArchive(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadArchive;
        await RunAsync(async token =>
        {
            Status.Text = T("Loading saved games…", "Oyunlar yükleniyor…");
            var archive = await Task.Run(() => GameArchive.Load(_session.Select(item => item.Game), token), token);
            token.ThrowIfCancellationRequested();
            _unreadable = archive.Unreadable;
            var selected = _selected;
            _games.InsertRange(0, archive.Games.Select(game =>
                new SessionGame(RecordingName(game.FilePath!), game)));
            Games.Items.Refresh();
            Games.SelectedItem = selected ?? _games.LastOrDefault();
            return T($"Saved games loaded: {archive.Games.Count}", $"Yüklenen oyun sayısı: {archive.Games.Count}") + Skipped;
        });
    }

    private static string RecordingName(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        int split = name.LastIndexOf('_');
        return split > 0 && Guid.TryParseExact(name[(split + 1)..], "N", out _)
            ? name[..split].Replace('_', ' ') : name;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected?.Game.FilePath is not string path || MessageBox.Show(this,
            T($"Move {_selected} to the Recycle Bin?", $"{_selected} kaydını Geri Dönüşüm Kutusu’na taşıyalım mı?"),
            "ChessTrainer", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        try
        {
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            _games.Remove(_selected);
            _session.Remove(_selected);
            _selected = null;
            Games.SelectedIndex = -1;
            Games.Items.Refresh();
            Games.SelectedIndex = _games.Count - 1;
            if (_selected is null)
            {
                Moves.ItemsSource = null;
                Board.Children.Clear();
                FenText.Text = Counter.Text = PositionText.Text = Details.Text = Evaluation.Text = "";
                DrawPlot();
                RefreshControls();
            }
        }
        catch (Exception ex)
        {
            Status.Text = T($"Could not delete game. {ex.Message}", $"Oyun silinemedi. {ex.Message}");
        }
    }

    private void Game_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Games.SelectedItem is not SessionGame selected)
            return;
        _selected = selected;
        _ply = 0;
        RefreshControls();
        if (Filter.SelectedIndex != 0)
            Filter.SelectedIndex = 0;
        else
            ListMoves();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ListMoves();

    private sealed record MoveRow(int Ply, string Name, string? Score, string? Grade, string? Miss);

    private void ListMoves()
    {
        if (_selected is null)
            return;

        var report = _selected.Analysis;
        Errors.Content = $"{T("Errors", "Hatalar")} ({report?.Count(p => p.IsError) ?? 0})";
        Misses.Content = $"{T("Missed mates", "Kaçan matlar")} ({report?.Count(p => p.MissedMate) ?? 0})";
        var rows = new List<MoveRow>();
        var moves = _selected.Game.Moves;
        for (int i = 0; i <= moves.Count; i++)
        {
            var point = report?[i];
            if ((Filter.SelectedIndex == 1 && point?.IsError != true) ||
                (Filter.SelectedIndex == 2 && point?.MissedMate != true))
                continue;

            var review = point?.Review;
            rows.Add(new MoveRow(i, i == 0 ? T("Start", "Başlangıç") : moves[i - 1].Numbered, Translate(point?.Score),
                Translate(review?.Grade), review?.MissedMateIn is int mate ? T($"Missed #{mate}", $"Kaçtı #{mate}") : null));
        }
        Moves.ItemsSource = rows;
        if (rows.Count == 0)
        {
            ShowPosition();
            Details.Text = T("No moves match this filter.", "Bu filtreyle eşleşen hamle yok.");
            return;
        }
        var row = rows.FirstOrDefault(r => r.Ply == _ply) ?? rows[0];
        Moves.SelectedItem = row;
        Moves.ScrollIntoView(row);
    }

    private void Move_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (Moves.SelectedItem is MoveRow row)
        {
            _ply = row.Ply;
            ShowPosition();
        }
    }

    private void GoTo(int ply)
    {
        if (_selected is null)
            return;
        _ply = Math.Clamp(ply, 0, _selected.Game.Moves.Count);
        if (Filter.SelectedIndex != 0)
            Filter.SelectedIndex = 0;
        Moves.SelectedIndex = _ply;
        Moves.ScrollIntoView(Moves.SelectedItem);
    }

    private void First_Click(object sender, RoutedEventArgs e) => GoTo(0);
    private void Previous_Click(object sender, RoutedEventArgs e) => GoTo(_ply - 1);
    private void Next_Click(object sender, RoutedEventArgs e) => GoTo(_ply + 1);
    private void Last_Click(object sender, RoutedEventArgs e) => GoTo(int.MaxValue);
    private void Flip_Click(object sender, RoutedEventArgs e)
    {
        _flipped = !_flipped;
        ShowPosition();
    }

    private void Study_Click(object sender, RoutedEventArgs e)
    {
        StudyFen = _selected!.Game.FenAt(_ply);
        DialogResult = true;
    }

    private void ShowPosition()
    {
        if (_selected is null)
            return;
        var game = _selected.Game;
        string fen = game.FenAt(_ply);
        var fields = fen.Split(' ');
        var move = _ply == 0 ? null : game.Moves[_ply - 1];
        var point = _selected.Analysis?[_ply];
        FenText.Text = fen;
        Counter.Text = $"{_ply} / {game.Moves.Count}";
        PositionText.Text = $"{move?.Numbered ?? T("Start", "Başlangıç")}   ·   {Translate(fields[1] == "w" ? "White to move" : "Black to move")}";
        Details.Text = point?.Review is { } review
            ? $"{Translate(review.Grade)}    {Translate(review.Note)}" + (review.BetterLine is null ? "" : $"\n{T("Better line", "Daha iyi devam")}   {review.BetterLine}")
            : point is null ? T("Analyze the game to find errors and missed mates.", "Hataları ve kaçan matları bulmak için oyunu analiz et.")
            : _ply == 0 ? T("Initial position", "İlk konum") : T("Move evaluation unavailable.", "Hamle değerlendirilemedi.");
        Evaluation.Text = point?.WhiteChance is double chance
            ? $"{chance:0.0}%   ·   {Translate(point.Score)}" : point is null ? T("Awaiting analysis", "Analiz bekleniyor") : T("Score unavailable", "Puan yok");
        if (point is not null)
            foreach (var tactic in point.PlayedTactics)
                Details.Text += $"\n{T("Played", "Oynanan")} {Translate(tactic.Kind.ToString())} · {Explain(tactic.Description)}";
        if (point?.Advice is { } advice)
            Details.Text += $"\n{T("Review", "İnceleme")} · {Translate(advice.Topic)} · {Explain(advice.Explanation)}";
        DetailScroll.ScrollToTop();
        BoardDiagram.Draw(Board, fields[0], _flipped, move?.Move.Uci);
        DrawPlot();
    }

    private async void Coach_Click(object sender, RoutedEventArgs e)
    {
        if (_practice is null)
        {
            await RunAsync(async token =>
            {
                Status.Text = T("Loading practice library…", "Bulmacalar yükleniyor…");
                try
                {
                    _practice = await Task.Run(() => new PracticeBook(Path.Combine(ConfigStore.DataDir, "practice.json")), token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _practice = new PracticeBook();
                    return T($"Practice file could not be loaded. {ex.Message}", $"Alıştırma dosyası yüklenemedi. {ex.Message}");
                }
                return T("Practice library ready.", "Bulmacalar hazır.");
            });
        }
        if (!_closeRequested && _practice is not null)
            new CoachWindow(_practice, _selected?.Analysis, _config) { Owner = this }.ShowDialog();
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = T("Portable Game Notation|*.pgn|All files|*.*", "Portable Game Notation|*.pgn|Tüm dosyalar|*.*") };
        if (dialog.ShowDialog(this) != true)
            return;
        await RunAsync(async token =>
        {
            Status.Text = T("Reading PGN…", "PGN okunuyor…");
            string path = dialog.FileName;
            var game = await Task.Run(() => Pgn.Load(path, token), token);
            token.ThrowIfCancellationRequested();
            string name = Path.GetFileNameWithoutExtension(path);
            if (game.Tags.TryGetValue("White", out var white) && game.Tags.TryGetValue("Black", out var black)
                && white != "?" && black != "?")
                name = $"{white} – {black}";
            var item = new SessionGame(name, game);
            _session.Add(item);
            _games.Add(item);
            Games.Items.Refresh();
            Games.SelectedItem = item;
            return T("Imported the main line. Comments and variations are omitted.", "Ana varyant içe aktarıldı. Yorumlar ve yan varyantlar atlandı.");
        });
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "Portable Game Notation|*.pgn", DefaultExt = ".pgn", FileName = "game.pgn" };
        if (dialog.ShowDialog(this) != true)
            return;
        try
        {
            string file = dialog.FileName;
            Pgn.Save(_selected!.Game, file, overwrite: true);
            Status.Text = T($"Exported {Path.GetFileName(file)}", $"{Path.GetFileName(file)} dışa aktarıldı");
        }
        catch (Exception ex)
        {
            Status.Text = T($"Export failed. {ex.Message}", $"Dışa aktarma başarısız. {ex.Message}");
        }
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (_operation is not null)
        {
            _operation.Cancel();
            return;
        }
        if (_selected is not { } selected)
            return;

        await RunAsync(async token =>
        {
            int count = selected.Game.Moves.Count + 1;
            Progress.Maximum = count;
            Status.Text = T($"Analyzing {count} positions…", $"{count} konum analiz ediliyor…");
            var progress = new Progress<int>(n =>
            {
                if (_operation?.Token == token && !token.IsCancellationRequested)
                {
                    Progress.Value = n;
                    Status.Text = T($"Analyzed {n} of {count} positions", $"{n} / {count} konum analiz edildi");
                }
            });
            var report = await Task.Run(() =>
            {
                using var engine = new StockfishEngine(options: EngineOptions.FromConfig(_config) with { LimitStrength = false });
                return GameAnalyzer.Analyze(selected.Game, engine, _config.EngineMoveTimeMs, token, progress);
            }, token);
            token.ThrowIfCancellationRequested();
            selected.Analysis = report;
            ListMoves();
            return T($"{report.Count(p => p.IsError)} errors   ·   {report.Count(p => p.MissedMate)} missed mates   ·   {count} positions", $"{report.Count(p => p.IsError)} hata   ·   {report.Count(p => p.MissedMate)} kaçan mat   ·   {count} konum");
        });
    }

    private async Task RunAsync(Func<CancellationToken, Task<string>> operation)
    {
        using var owner = new CancellationTokenSource();
        _operation = owner;
        RefreshControls();
        Progress.Value = 0;
        string message;
        try
        {
            message = await operation(owner.Token);
        }
        catch (OperationCanceledException) when (owner.IsCancellationRequested)
        {
            message = T("Cancelled.", "İptal edildi.");
        }
        catch (Exception ex)
        {
            message = ex.Message;
        }
        finally
        {
            _operation = null;
            RefreshControls();
            if (_closeRequested)
                Close();
        }
        Status.Text = message;
    }
}
