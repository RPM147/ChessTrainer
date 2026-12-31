using System.Text.RegularExpressions;

namespace ChessTrainer.App.Panel;

internal static partial class Ui
{
    // Keep the engine, PGN and persisted practice data language independent.
    private static string TranslateMate(string text) => Regex.Replace(text,
        @"(Missed mate in|Allows mate in|White mates in|Black mates in) (\d+)", m =>
        {
            string n = m.Groups[2].Value;
            return m.Groups[1].Value switch
            {
                "Missed mate in" => $"{n} hamlede mat kaçtı",
                "Allows mate in" => $"{n} hamlede mata izin veriyor",
                "White mates in" => $"Beyaz {n} hamlede mat eder",
                _ => $"Siyah {n} hamlede mat eder"
            };
        });

    // Phase 20 stores complete English sentences, including SAN and coordinates.
    // Translate only the known templates at display time, including old saved puzzles.
    public static string Explain(string text)
    {
        if (!Turkish)
            return text;

        static string Piece(string name) => name switch
        {
            "king" => "şah", "queen" => "vezir", "rook" => "kale",
            "bishop" => "fil", "knight" => "at", "pawn" => "piyon", _ => name
        };

        string result = TranslateMate(text);
        void Replace(string pattern, MatchEvaluator format) =>
            result = Regex.Replace(result, pattern, format, RegexOptions.NonBacktracking);

        Replace(@"(\S+) ends the game immediately\.", m => $"{m.Groups[1]} oyunu hemen bitirir.");
        Replace(@"(\S+) captures a pawn en passant\.", m => $"{m.Groups[1]} ile geçerken piyon alınır.");
        Replace(@"(\S+) captures the (\w+) on ([a-h][1-8])\.",
            m => $"{m.Groups[1]} ile {m.Groups[3]} karesindeki {Piece(m.Groups[2].Value)} alınır.");
        Replace(@"(\S+) promotes the pawn to a (\w+)\.",
            m => $"{m.Groups[1]} ile piyon {Piece(m.Groups[2].Value)} olur.");
        Replace(@"(\S+) gives check, so the opponent must answer the check\.",
            m => $"{m.Groups[1]} şah çeker. Rakip şah tehdidini gidermek zorunda.");
        Replace(@"After ((?:\d+\.{1,3} )?\S+), Stockfish suggests (\S+) for the opponent\.",
            m => $"{m.Groups[1]} sonrasında Stockfish rakibe {m.Groups[2]} öneriyor.");
        Replace(@"Estimated chance for (White|Black) with (\S+) is ([\d.]+)% versus ([\d.]+)% after ((?:\d+\.{1,3} )?\S+)\.",
            m => $"{Translate(m.Groups[1].Value)} için tahmini kazanma olasılığı {m.Groups[2]} ile %{m.Groups[3].Value.Replace('.', ',')}, {m.Groups[5]} ile %{m.Groups[4].Value.Replace('.', ',')}.");
        const string piece = @"(\w+) on ([a-h][1-8])";
        Replace($"The {piece} (pins|attacks) the {piece} (to|with|and) the {piece}( behind it| at once)?\\.", m =>
        {
            string At(int i) => $"{m.Groups[i + 1]} karesindeki {Piece(m.Groups[i].Value)}";
            return m.Groups[6].Value switch
            {
                "to" => $"{At(1)} açmaz yaratır. {At(4)} hareket ederse {At(7)} saldırıya açık kalır.",
                "with" => $"{At(1)} şiş yapar. {At(4)} çekilirse arkasındaki {At(7)} hedef olur.",
                _ => $"{At(1)} çatal yapar. Hem {At(4)} hem de {At(7)} tehdit altında."
            };
        });
        return result;
    }

    public static string Translate(string? message)
    {
        if (string.IsNullOrEmpty(message) || !Turkish)
            return message ?? "";

        foreach (var (_, english, turkish) in Labels)
            if (english == message)
                return turkish;

        return message switch
        {
            "Only move" => "Tek hamle",
            "Best" => "En iyi",
            "Excellent" => "Mükemmel",
            "Good" => "İyi",
            "Inaccuracy" => "Küçük hata",
            "Mistake" => "Hata",
            "Blunder" => "Büyük hata",
            "Equal" => "Eşit",
            "White is slightly better" => "Beyaz biraz üstün",
            "Black is slightly better" => "Siyah biraz üstün",
            "White is better" => "Beyaz üstün",
            "Black is better" => "Siyah üstün",
            "White is winning" => "Beyaz kazanıyor",
            "Black is winning" => "Siyah kazanıyor",
            "Checkmate" or "Mate" => "Mat",
            "Stalemate" => "Pat",
            "Draw" => "Berabere",
            "Opening" => "Açılış",
            "Middlegame" => "Oyun ortası",
            "Endgame" => "Oyun sonu",
            "Capture" => "Taş alma",
            "Position" => "Konum",
            "Fork" => "Çatal",
            "Pin" => "Açmaz",
            "Skewer" => "Şiş",
            "Evaluation unavailable" => "Değerlendirme yok",
            "Analysis unavailable" => "Analiz yok",
            "Invalid position. Check Turn and board recognition." => "Geçersiz konum. Hamle sırasını ve tahta tanımayı kontrol et.",
            "Starting" => "Başlatılıyor",
            "Stopping" => "Durduruluyor",
            "Running" => "Çalışıyor",
            "Already running" => "Zaten çalışıyor",
            "Not running" => "Çalışmıyor",
            "Engine restarted" => "Motor yeniden başlatıldı",
            "Held" => "Korundu",
            "Cleared" => "Temizlendi",
            "Analyzing" => "Analiz ediliyor",
            "NoChange" => "Değişmedi",
            "Ready" => "Hazır",
            "ReadyFromCache" => "Önbellekten hazır",
            "Side detected: White at the bottom." => "Taraf algılandı: Beyaz altta.",
            "Side detected: Black at the bottom." => "Taraf algılandı: Siyah altta.",
            "Side: White at the bottom." => "Taraf: Beyaz altta.",
            "Side: Black at the bottom." => "Taraf: Siyah altta.",
            "Board coordinates are not readable. Keeping Player, Board and Turn." =>
                "Tahta koordinatları okunamıyor. Oyuncu, Tahta ve Hamle sırası ayarları korunuyor.",
            "Board relocated. Verifying position." => "Tahta yeniden bulundu. Konum doğrulanıyor.",
            "Cannot capture the board. Checking its location." => "Tahta yakalanamadı. Yeri kontrol ediliyor.",
            "Cannot capture the board. Use Locate Board." => "Tahta yakalanamadı. Tahtayı bul düğmesini kullan.",
            "Low confidence frame skipped; holding last hints" => "Düşük güvenli kare atlandı. Son ipuçları korunuyor.",
            "Low confidence persisted; overlay cleared" => "Güven düşük kaldı. İpuçları temizlendi.",
            Core.Vision.Vision.OtherPieceSetMessage => "Taşlar uyuşmuyor. Profili kontrol et veya yeni bir ad girip başlangıç konumunda otomatik kalibrasyon yap.",
            "Board region must be positive before Start" or "Board region must be positive before analyzing the current board"
                => "Önce tahta alanını ayarla.",
            "Position loaded into Study Analyzer" => "Konum çalışma tahtasına yüklendi",
            "Settings saved" => "Ayarlar kaydedildi",
            "Stop before saving settings" => "Ayarları kaydetmeden önce analizi durdur",
            "Locate board: no reliable board found. Use Calibrate to select manually." or
            "Auto calibrate: no reliable board found. Use Calibrate to select manually."
                => "Tahta bulunamadı. Elle seçmek için Kalibre et düğmesini kullan.",
            "Locate board cancelled" => "Tahta arama iptal edildi",
            "Calibration cancelled" or "Auto calibration cancelled" => "Kalibrasyon iptal edildi",
            "Study analyzer started" => "Konum analizi başladı",
            "Study analyzer finished" => "Konum analizi tamamlandı",
            "Board analyzer started" => "Tahta analizi başladı",
            "Board analyzer finished" => "Tahta analizi tamamlandı",
            _ => TranslateMate(message)
                .Replace("Use 1–40 letters, digits, spaces, underscores or hyphens for the profile.", "Profil adı için 1–40 harf, rakam, boşluk, alt çizgi veya tire kullan.")
                .Replace("Calibration quality check failed", "Kalibrasyon kalite kontrolü başarısız")
                .Replace("Vision validation failed", "Taşlar doğrulanamadı")
                .Replace("low confidence (", "güven düşük (")
                .Replace("white king not detected", "beyaz şah bulunamadı")
                .Replace("black king not detected", "siyah şah bulunamadı")
                .Replace("too few pieces detected", "çok az taş bulundu")
                .Replace("back-rank density too low", "arka sıralarda taş eksik")
                .Replace("pawn-rank density too low", "piyon sıralarında taş eksik")
                .Replace("Calibration quality check passed", "Kalibrasyon kalite kontrolü başarılı")
                .Replace("Board analysis rejected:", "Tahta analizi reddedildi:")
                .Replace("Detected board:", "Bulunan tahta:")
                .Replace("Manual selection refined to board:", "Seçim tahtaya hizalandı:")
                .Replace("Board located:", "Tahta bulundu:")
                .Replace("Existing templates kept.", "Mevcut şablonlar korundu.")
                .Replace("left=", "sol=").Replace("top=", "üst=").Replace("size=", "boyut=")
                .Replace("confidence=", "güven=").Replace("low squares=", "belirsiz kareler=")
                .Replace("Initial placement adopted.", "Başlangıç konumu alındı.")
                .Replace("Empty placement.", "Tahta boş.")
                .Replace("Placement unchanged.", "Konum değişmedi.")
                .Replace("Legal transition confirmed.", "Hamle doğrulandı.")
                .Replace("Legal transition pending confirmation.", "Hamle doğrulanıyor.")
                .Replace("Persistent unreachable placement adopted as baseline.", "Değişen konum başlangıç olarak alındı.")
                .Replace("Placement is not reachable from tracked state.", "Konum izlenen oyunla uyuşmuyor.")
                .Replace("Waiting for a confirmed move before analysis.", "Analiz için doğrulanmış bir hamle bekleniyor.")
                .Replace("Holding last hints.", "Son ipuçları korunuyor.")
                .Replace("Overlay cleared after repeated unstable frames.", "Kararsız görüntü nedeniyle ipuçları temizlendi.")
                .Replace("Settings error:", "Ayar hatası:")
                .Replace("Operation failed:", "İşlem başarısız:")
                .Replace("Study analyzer error:", "Konum analizi hatası:")
                .Replace("Board analyzer failed:", "Tahta analizi başarısız:")
                .Replace("Locate board error:", "Tahta arama hatası:")
                .Replace("Calibration error:", "Kalibrasyon hatası:")
                .Replace("Auto calibration error:", "Otomatik kalibrasyon hatası:")
                .Replace("Calibration failed:", "Kalibrasyon başarısız:")
                .Replace("Error:", "Hata:")
                .Replace("Stopped:", "Durduruldu:")
        };
    }
}
