using System.Windows;
using System.Windows.Media;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App.Panel;

internal static partial class Ui
{
    private static readonly (string Key, string English, string Turkish)[] Labels =
    [
        ("Setup", "Setup guide", "Kurulum rehberi"),
        ("DataFolder", "Open data folder", "Veri klasörünü aç"),
        ("SaveGames", "Automatically save games", "Oyunları otomatik kaydet"),
        ("Welcome", "Welcome to ChessTrainer", "ChessTrainer’a hoş geldin"),
        ("WelcomeTip", "Practice puzzles and review your games. Choose your language and theme at the top. You can skip any step.", "Bulmaca çöz ve oyunlarını incele. Yukarıdan dilini ve temayı seç. İstediğin adımı atlayabilirsin."),
        ("ImportOld", "I used ChessTrainer before", "Daha önce ChessTrainer kullandım"),
        ("EngineTip", "Stockfish analyzes positions and suggests moves. Check for updates, then press the same button to install the engine if needed.", "Stockfish konumları analiz eder ve hamle önerir. Güncellemeyi denetle. Gerekirse aynı düğmeyle motoru kur."),
        ("BoardTip", "Open your chess site. Show the starting position with rank numbers and file letters visible. Choose the color at the bottom. Keep the board fully visible during calibration.", "Satranç sitesini aç. Tahtayı başlangıç konumuna getir. Sayılar ve harfler görünsün. Alttaki rengi seç. Kalibrasyon sırasında tahtayı açıkta tut."),
        ("SelectManual", "Select manually", "Elle seç"),
        ("Done", "Ready to practice", "Çalışmaya hazırsın"),
        ("StartTipGuide", "Start tracks the board on your screen.", "Başlat ile ekrandaki tahtayı takip et."),
        ("HintTipGuide", "Press Hint for the piece, the target area and then the move.", "İpucu ile önce taşı, sonra bölgeyi ve son olarak hamleyi gör."),
        ("SideTipGuide", "For puzzles, turn on Detect my side to read the rank numbers.", "Bulmacalarda tahta numaralarını okumak için Tarafı otomatik bul’u aç."),
        ("FairPlay", "Do not use ChessTrainer in games against other people.", "Başkalarına karşı oynarken ChessTrainer kullanma."),
        ("GuideBack", "Back", "Geri"),
        ("GuideNext", "Next", "İleri"),
        ("Finish", "Finish", "Bitir"),
        ("GuideSkip", "Skip guide", "Rehberi atla"),
        ("Live", "Live", "Canlı"),
        ("Study", "Study board", "Çalışma tahtası"),
        ("Settings", "Settings", "Ayarlar"),
        ("Debug", "Debug", "Hata ayıklama"),
        ("Compact", "Compact", "Küçült"),
        ("Expand", "Expand", "Genişlet"),
        ("Pin", "Keep on top", "Hep üstte tut"),
        ("Unpin", "Stop keeping on top", "Üstte tutmayı bırak"),
        ("Dark", "Dark", "Koyu"),
        ("Light", "Light", "Açık"),
        ("Theme", "Change theme", "Temayı değiştir"),
        ("Language", "Language", "Dil"),
        ("Player", "Player", "Oyuncu"),
        ("Board", "Board", "Tahta"),
        ("Turn", "Turn", "Hamle sırası"),
        ("White", "White", "Beyaz"),
        ("Black", "Black", "Siyah"),
        ("WhiteBottom", "White at bottom", "Beyaz altta"),
        ("BlackBottom", "Black at bottom", "Siyah altta"),
        ("WhiteTurn", "White to move", "Hamle beyazda"),
        ("BlackTurn", "Black to move", "Hamle siyahta"),
        ("Strength", "Engine strength", "Motor gücü"),
        ("Full", "Full strength", "Tam güç"),
        ("Limited", "Limit Elo", "Elo sınırı"),
        ("Time", "Time (ms)", "Süre (ms)"),
        ("Hints", "Hints", "İpuçları"),
        ("Step", "Step by step", "Adım adım"),
        ("Arrows", "Show arrows", "Okları göster"),
        ("Start", "Start", "Başlat"),
        ("Stop", "Stop", "Durdur"),
        ("Stopped", "Stopped", "Durduruldu"),
        ("Locate", "Locate board", "Tahtayı bul"),
        ("Calibrate", "Calibrate", "Kalibre et"),
        ("AutoCal", "Auto calibrate", "Otomatik kalibre et"),
        ("Save", "Save settings", "Ayarları kaydet"),
        ("History", "History & PGN", "Geçmiş ve PGN"),
        ("StopReview", "Stop & review", "Durdur ve incele"),
        ("Session", "Training setup", "Antrenman ayarları"),
        ("Capture", "Board capture", "Tahta yakalama"),
        ("Analysis", "Analysis", "Analiz"),
        ("Last", "Your last move", "Son hamlen"),
        ("Hint", "Hint", "İpucu"),
        ("Hide", "Hide", "Gizle"),
        ("Better", "Show better move", "Daha iyi hamleyi göster"),
        ("Waiting", "Waiting for analysis.", "Analiz bekleniyor."),
        ("Profile", "Piece profile", "Taş profili"),
        ("ProfileTip", "Choose a saved profile or type a new name before calibration.", "Kayıtlı profil seç veya kalibrasyondan önce yeni bir ad yaz."),
        ("AutoProfile", "Auto-select set", "Taş setini otomatik seç"),
        ("AutoLocate", "Find board if lost", "Kaybolan tahtayı ara"),
        ("AutoSide", "Detect my side", "Tarafı otomatik bul"),
        ("AutoSideTip", "Reads the 1-8 digits on the board to set Player, Board and Turn. Made for puzzles.",
            "Tahtadaki 1-8 rakamlarını okuyup Oyuncu, Tahta ve Hamle sırasını ayarlar. Bulmacalar için."),
        ("SwitchSide", "Switch side", "Taraf değiştir"),
        ("LocateTip", "Allow local screen scans when tracking loses the board.", "Tahta kaybolduğunda yerel ekran taramasına izin ver."),
        ("AnalyzeBoard", "Analyze screen", "Ekranı analiz et"),
        ("AnalyzeFen", "Analyze FEN", "FEN analizi"),
        ("StudyTip", "Select a piece and a highlighted destination. Paste a FEN below to study another position.", "Bir taş ve işaretli hedef kareyi seç. Farklı bir konum için aşağıya FEN yapıştır."),
        ("Load", "Load FEN", "FEN yükle"),
        ("Reset", "New board", "Yeni tahta"),
        ("Undo", "Undo", "Geri al"),
        ("Redo", "Redo", "Yinele"),
        ("Flip", "Flip", "Çevir"),
        ("Promote", "Promote to", "Terfi taşı"),
        ("Queen", "Queen", "Vezir"),
        ("Rook", "Rook", "Kale"),
        ("Knight", "Knight", "At"),
        ("Bishop", "Bishop", "Fil"),
        ("Engine", "Engine", "Motor"),
        ("Region", "Board region", "Tahta bölgesi"),
        ("Left", "Left", "Sol"),
        ("Top", "Top", "Üst"),
        ("Width", "Width", "Genişlik"),
        ("Height", "Height", "Yükseklik"),
        ("Threads", "Threads (0 = auto)", "İş parçacığı (0 = otomatik)"),
        ("Hash", "Hash (16–4096 MB)", "Önbellek (16–4096 MB)"),
        ("Vision", "Recognition", "Görüntü tanıma"),
        ("Confidence", "Confidence", "Güven"),
        ("MinConf", "Min. confidence (0–1)", "En düşük güven (0–1)"),
        ("MaxLow", "Uncertain squares (0–64)", "Belirsiz kare sınırı (0–64)"),
        ("Samples", "Save failed board captures", "Başarısız tahta görüntülerini kaydet"),
        ("Keys", "Global shortcuts", "Genel kısayollar"),
        ("KeysTip", "Leave blank to disable. Use F1–F24 or a modifier and a key, e.g. Ctrl+F7.", "Kapatmak için boş bırak. F1–F24 veya Ctrl+F7 gibi bir birleşim kullan."),
        ("StartStop", "Start / stop", "Başlat / durdur"),
        ("Best", "Better move", "Daha iyi hamle"),
        ("Side", "Side", "Sıra"),
        ("Desync", "Desync count", "Eşleşmeme sayısı"),
        ("Uncertain", "Uncertain squares", "Belirsiz kareler"),
        ("Log", "Status log", "Durum günlüğü"),
        ("Perf", "Performance", "Performans"),
        ("LiveFen", "Tracked FEN", "İzlenen FEN"),
        ("LastFen", "Last analyzed FEN", "Son analiz edilen FEN"),
        ("SettingsTip", "Stop tracking before saving. Changes also apply on Start.", "Kaydetmeden önce takibi durdur. Başlat düğmesi de değişiklikleri uygular."),
        ("Code", "Position (FEN)", "Konum (FEN)"),
        ("MoveTime", "Think time (50–60,000 ms)", "Düşünme süresi (50–60.000 ms)"),
        ("SelectBoard", "Select board", "Tahtayı seç"),
        ("Drag", "Drag a rectangle over the board, corner to corner. Press Esc to cancel.", "Tahtanın bir köşesinden karşı köşesine sürükle. İptal için Esc tuşuna bas."),
        ("Preview", "Auto Calibration Preview", "Otomatik kalibrasyon önizlemesi"),
        ("Confirm", "Confirm settings", "Ayarları doğrula"),
        ("Approve", "Approve", "Onayla"),
        ("Retry", "Retry", "Tekrar dene"),
        ("Manual", "Manual", "Elle seç"),
        ("Cancel", "Cancel", "İptal"),
        ("CoachTitle", "Personal coach · ChessTrainer", "Kişisel antrenör · ChessTrainer"),
        ("PersonalCoach", "Personal coach", "Kişisel antrenör"),
        ("SavePuzzles", "Save puzzles", "Bulmacaları kaydet"),
        ("StoreTip", "Store this side's exercises and future attempts in practice.json on this PC", "Bu rengin alıştırmalarını ve denemelerini bu bilgisayarda practice.json dosyasına kaydet"),
        ("ChooseSide", "Choose game side or saved puzzles", "Renk veya kayıtlı bulmacaları seç"),
        ("GameWhite", "This game · White", "Bu oyun · Beyaz"),
        ("GameBlack", "This game · Black", "Bu oyun · Siyah"),
        ("Saved", "Saved puzzles", "Kayıtlı bulmacalar"),
        ("PracticeTopic", "Practice topic", "Çalışma konusu"),
        ("PickSquares", "Select two squares or type a move such as Nf3 or g1f3.", "İki kare seç veya Nf3 ya da g1f3 gibi bir hamle yaz."),
        ("Check", "Check", "Kontrol et"),
        ("Reveal", "Reveal", "Göster"),
        ("RevealTip", "Show the answer and schedule a retry in 10 minutes", "Yanıtı göster ve 10 dakika sonrası için tekrar planla"),
        ("YourMove", "Your move", "Hamlen"),
        ("NextPuzzle", "Next puzzle", "Sonraki bulmaca"),
        ("Performance", "Game performance", "Oyun performansı"),
        ("Phase", "Phase", "Evre"),
        ("Graded", "Graded", "Puanlı"),
        ("Errors", "Errors", "Hatalar"),
        ("Missed", "Missed #", "Kaçan mat"),
        ("AvgLoss", "Avg loss", "Ort. kayıp"),
        ("LossTip", "Average loss in win chance, in percentage points. Missed mates may also count as errors.", "Kazanma olasılığındaki ortalama kayıp, yüzde puan cinsinden. Kaçırılan matlar hatalara da dahil olabilir."),
        ("PracticeTopicTitle", "Practice by topic", "Konuya göre alıştırma"),
        ("Attempts", "Correct attempts across all sets, weakest topics first", "Tüm setlerde doğru denemeler, en zayıf konudan başlayarak"),
        ("GamesTitle", "Game history · ChessTrainer", "Oyun geçmişi · ChessTrainer"),
        ("Games", "Game history", "Oyun geçmişi"),
        ("DeleteGame", "Delete", "Sil"),
        ("Export", "Export PGN", "PGN dışa aktar"),
        ("Import", "Import PGN", "PGN içe aktar"),
        ("Coach", "Coach", "Antrenör"),
        ("TrainTip", "Train on analyzed mistakes or review saved puzzles", "Hataların üzerinde çalış veya kayıtlı bulmacaları tekrar et"),
        ("Recorded", "Recorded and imported games", "Kaydedilen ve içe aktarılan oyunlar"),
        ("EmptyGame", "Import a PGN or record a game with Start.", "PGN içe aktar veya Başlat ile bir oyun kaydet."),
        ("First", "First position", "İlk konum"),
        ("Previous", "Previous position", "Önceki konum"),
        ("Next", "Next position", "Sonraki konum"),
        ("Final", "Last position", "Son konum"),
        ("OpenStudy", "Open in Study", "Çalışmada aç"),
        ("SelectedFen", "Selected FEN", "Seçilen FEN"),
        ("Moves", "Moves", "Hamleler"),
        ("Filter", "Filter moves", "Hamleleri filtrele"),
        ("AllMoves", "All moves", "Tüm hamleler"),
        ("Misses", "Missed mates", "Kaçan matlar"),
        ("MainLine", "Main line", "Ana varyant"),
        ("Chart", "White win chance", "Beyazın kazanma olasılığı"),
        ("AnalyzeGame", "Analyze game", "Oyunu analiz et"),
    ];

    public static bool Turkish { get; private set; }
    public static bool Dark { get; private set; }
    public static string T(string english, string turkish) => Turkish ? turkish : english;

    public static void Apply(UiLanguage language, UiTheme theme)
    {
        Turkish = language == UiLanguage.Turkish;
        Dark = theme == UiTheme.Dark;
        var resources = Application.Current.Resources;
        if (!resources.Contains("PanelStylesLoaded"))
        {
            resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("/ChessTrainer.App;component/Panel/PanelStyles.xaml", UriKind.Relative)
            });
            resources["PanelStylesLoaded"] = true;
        }

        foreach (var (key, english, turkish) in Labels)
            resources["L." + key] = T(english, turkish);

        Brush ColorBrush(string light, string dark)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Dark ? dark : light));
            brush.Freeze();
            return brush;
        }
        resources["Page"] = ColorBrush("#F2F5F7", "#11191F");
        resources["Ink"] = ColorBrush("#1B3141", "#EDF4F7");
        resources["Muted"] = ColorBrush("#476071", "#B0C4CE");
        resources["Edge"] = ColorBrush("#D0DCE2", "#42545F");
        resources["Surface"] = ColorBrush("#FFFFFF", "#1C2932");
        resources["Field"] = ColorBrush("#F7F9FB", "#142029");
        resources["Tint"] = ColorBrush("#DCEFE9", "#1B413C");
        resources["Accent"] = ColorBrush("#0B6655", "#7FE0C6");
        resources["Warning"] = ColorBrush("#973710", "#FFB476");
    }
}
