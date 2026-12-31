using GeraChessBoard = global::Chess.ChessBoard;

namespace ChessTrainer.Core.Chess;

internal enum PositionStatus { Invalid, Playable, Checkmate, Stalemate }

public static class GameLogic
{
    public const string StartPlacement = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR";

    // Gera.Chess appends '$' on stalemate. It is not part of standard SAN.
    internal static string StandardSan(string? san) => san?.TrimEnd('$') ?? "";

    internal static string Uci(global::Chess.Move move) =>
        $"{move.OriginalPosition}{move.NewPosition}" +
        (move.Promotion is { } promotion ? char.ToLowerInvariant(promotion.ToFenChar()).ToString() : "");

    private static readonly HashSet<char> PieceChars = new("PNBRQKpnbrqk");

    public static char? InferSideToMove(
        string prevPlacement, string currPlacement, string? enPassant = null, string? castlingRights = null)
    {
        if (string.IsNullOrWhiteSpace(prevPlacement)
            || string.IsNullOrWhiteSpace(currPlacement)
            || string.Equals(prevPlacement, currPlacement, StringComparison.Ordinal))
        {
            return null;
        }

        // Only callers without history may infer rights from placement alone.
        string castling;
        try
        {
            castling = DerivePositionalCastling(prevPlacement);
            if (castlingRights is not null)
                castling = IntersectCastling(castling, castlingRights);
        }
        catch (FormatException)
        {
            return null;
        }

        string epField = NormalizeEnPassant(enPassant);
        foreach (char mover in new[] { 'w', 'b' })
        {
            try
            {
                string ep = EnPassantAppliesToMover(epField, mover) ? epField : "-";
                string fen = BuildFen(prevPlacement, mover, castling, ep);
                if (!GeraChessBoard.TryLoadFromFen(fen, out var board))
                    continue;

                foreach (var move in board.Moves(allowAmbiguousCastle: false, generateSan: false))
                {
                    try
                    {
                        var next = GeraChessBoard.LoadFromFen(fen);
                        if (!next.Move(move))
                            continue;

                        if (string.Equals(PlacementFromFen(next.ToFen()), currPlacement, StringComparison.Ordinal))
                            return OppositeSide(mover);
                    }
                    catch
                    {
                        // GUIDE Lesson 11: chess-library failures mean unknown, not fatal.
                    }
                }
            }
            catch
            {
                // Try the other mover; malformed positions are treated as unknown.
            }
        }

        return null;
    }

    internal static bool ValidSetup(string fen)
    {
        if (fen.Length > 128 || fen.Split(' ') is not [var board, var turn, var rights, var ep, var half, var full]
            // Leave room below the engine's limits for the moves played from here.
            || !int.TryParse(half, out int h) || h > 500 || !int.TryParse(full, out int f) || f > 5000
            || !GameLogic.IsValidPosition(fen))
            return false;

        // A library can load FEN even when a castling rook or the pawn
        // indicated by the double push is missing. Check before replay/UCI.
        string possible = GameLogic.DerivePositionalCastling(board);
        if (rights != "-" && !rights.All(possible.Contains))
            return false;
        if (ep == "-")
            return true;
        if (ep.Length != 2 || ep[0] is < 'a' or > 'h' || ep[1] != (turn == "w" ? '6' : '3'))
            return false;
        var squares = GameLogic.PlacementToSquares(board);
        return squares[ep] is null && (turn == "w"
            ? squares[$"{ep[0]}5"] == 'p' && squares[$"{ep[0]}7"] is null
            : squares[$"{ep[0]}4"] == 'P' && squares[$"{ep[0]}2"] is null);
    }

    public static bool IsValidPosition(string fen) => GetPositionStatus(fen) != PositionStatus.Invalid;

    // Stockfish exits on these placements. Vision treats them as a misread frame.
    internal static bool HasSupportedMaterial(string placement)
    {
        string[] ranks = placement.Split('/');
        if (ranks[0].Contains('P') || ranks[0].Contains('p') || ranks[^1].Contains('P') || ranks[^1].Contains('p'))
            return false;

        // Every piece beyond the starting set needs a promoted pawn.
        bool Possible(string set)
        {
            int Count(char piece) => placement.Count(c => c == piece);
            return Count(set[0]) + Math.Max(0, Count(set[1]) - 1) + Math.Max(0, Count(set[2]) - 2)
                + Math.Max(0, Count(set[3]) - 2) + Math.Max(0, Count(set[4]) - 2) <= 8;
        }
        return Possible("PQRBN") && Possible("pqrbn");
    }

    internal static PositionStatus GetPositionStatus(string fen)
    {
        try
        {
            var fields = SplitFen(fen);
            if (fields.Length < 2 || !HasSupportedMaterial(fields[0])
                || fields.Length >= 5 && (!int.TryParse(fields[4], out int half) || half is < 0 or > 1000)
                || fields.Length >= 6 && (!int.TryParse(fields[5], out int full) || full is < 1 or > 10000))
                return PositionStatus.Invalid;

            var squares = PlacementToSquares(fields[0]);
            if (squares.Values.Count(piece => piece == 'K') != 1
                || squares.Values.Count(piece => piece == 'k') != 1)
            {
                return PositionStatus.Invalid;
            }

            char sideToMove = fields[1] is [var side] ? side : '\0';
            if (sideToMove is not ('w' or 'b')
                || fields.Length >= 4 && fields[3] != "-" && !fields[3].EndsWith(sideToMove == 'w' ? '6' : '3'))
                return PositionStatus.Invalid;

            if (!GeraChessBoard.TryLoadFromFen(fen, out var board))
                return PositionStatus.Invalid;
            if (sideToMove == 'w' ? board.BlackKingChecked : board.WhiteKingChecked)
                return PositionStatus.Invalid;
            if (board.Moves(allowAmbiguousCastle: false, generateSan: false).Any())
                return PositionStatus.Playable;
            return board.WhiteKingChecked || board.BlackKingChecked
                ? PositionStatus.Checkmate
                : PositionStatus.Stalemate;
        }
        catch
        {
            return PositionStatus.Invalid;
        }
    }

    public static string BuildFen(
        string placement,
        char side,
        string castling,
        string? enPassant = null,
        int halfmoveClock = 0,
        int fullmoveNumber = 1) =>
        $"{placement} {side} {NormalizeCastling(castling)} {NormalizeEnPassant(enPassant)}"
            + $" {Math.Max(0, halfmoveClock)} {Math.Max(1, fullmoveNumber)}";

    /// <summary>
    /// Castling rights implied by piece placement alone: kings and rooks still
    /// on their home squares. This is the widest possible set; real rights can
    /// only be narrower and are tracked statefully by <see cref="GameState"/>.
    /// </summary>
    public static string DerivePositionalCastling(string placement)
    {
        var squares = PlacementToSquares(placement);
        var rights = new List<char>(4);

        if (squares["e1"] == 'K')
        {
            if (squares["h1"] == 'R')
                rights.Add('K');
            if (squares["a1"] == 'R')
                rights.Add('Q');
        }

        if (squares["e8"] == 'k')
        {
            if (squares["h8"] == 'r')
                rights.Add('k');
            if (squares["a8"] == 'r')
                rights.Add('q');
        }

        return rights.Count == 0 ? "-" : string.Concat(rights);
    }

    /// <summary>
    /// Keeps only the rights present in both fields. Intersecting tracked
    /// rights with positional rights after every confirmed move makes a lost
    /// right permanent even when the piece later returns home (FIX Phase 2.1).
    /// </summary>
    public static string IntersectCastling(string left, string right)
    {
        var kept = "KQkq".Where(flag => left.Contains(flag) && right.Contains(flag)).ToArray();
        return kept.Length == 0 ? "-" : new string(kept);
    }

    /// <summary>
    /// Derives move facts from two placements of a confirmed single-move
    /// transition: capture (piece count drop), pawn move (a mover pawn left its
    /// square, including promotions), and the en passant target after a double
    /// push. The target is only reported when an enemy pawn could actually
    /// capture, which is also what strict FEN parsers expect.
    /// </summary>
    public static PlacementTransition AnalyzeTransition(
        string prevPlacement,
        string currPlacement,
        char mover)
    {
        var previous = PlacementToSquares(prevPlacement);
        var current = PlacementToSquares(currPlacement);

        bool isCapture = CountPieces(current) < CountPieces(previous);
        char moverPawn = mover == 'w' ? 'P' : 'p';
        bool isPawnMove = previous.Any(square =>
            square.Value == moverPawn && current[square.Key] != moverPawn);

        return new PlacementTransition(isCapture, isPawnMove, FindEnPassantTarget(previous, current, mover));
    }

    private static int CountPieces(IReadOnlyDictionary<string, char?> squares) =>
        squares.Values.Count(piece => piece is not null);

    private static string? FindEnPassantTarget(
        IReadOnlyDictionary<string, char?> previous,
        IReadOnlyDictionary<string, char?> current,
        char mover)
    {
        char moverPawn = mover == 'w' ? 'P' : 'p';
        char enemyPawn = mover == 'w' ? 'p' : 'P';
        int fromRank = mover == 'w' ? 2 : 7;
        int toRank = mover == 'w' ? 4 : 5;
        int targetRank = mover == 'w' ? 3 : 6;

        for (char file = 'a'; file <= 'h'; file++)
        {
            bool doublePush = previous[$"{file}{fromRank}"] == moverPawn
                && current[$"{file}{fromRank}"] is null
                && previous[$"{file}{toRank}"] is null
                && current[$"{file}{toRank}"] == moverPawn
                && previous[$"{file}{targetRank}"] is null
                && current[$"{file}{targetRank}"] is null;
            if (!doublePush)
                continue;

            return HasAdjacentEnemyPawn(current, file, toRank, enemyPawn)
                ? $"{file}{targetRank}"
                : null;
        }

        return null;
    }

    private static bool HasAdjacentEnemyPawn(
        IReadOnlyDictionary<string, char?> current,
        char file,
        int rank,
        char enemyPawn)
    {
        foreach (char adjacent in new[] { (char)(file - 1), (char)(file + 1) })
        {
            if (adjacent is >= 'a' and <= 'h' && current[$"{adjacent}{rank}"] == enemyPawn)
                return true;
        }

        return false;
    }

    public static IReadOnlyDictionary<string, char?> PlacementToSquares(string placement)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(placement);

        var rows = placement.Split('/');
        if (rows.Length != 8)
            throw new FormatException("A placement field must contain exactly 8 ranks.");

        var squares = new Dictionary<string, char?>(64, StringComparer.Ordinal);
        for (int row = 0; row < rows.Length; row++)
        {
            int file = 0;
            int rank = 8 - row;
            foreach (char token in rows[row])
            {
                if (token is >= '1' and <= '8')
                {
                    int emptyCount = token - '0';
                    for (int i = 0; i < emptyCount; i++)
                    {
                        AddSquare(squares, file, rank, null);
                        file++;
                    }
                }
                else if (PieceChars.Contains(token))
                {
                    AddSquare(squares, file, rank, token);
                    file++;
                }
                else
                {
                    throw new FormatException($"Invalid placement token '{token}'.");
                }
            }

            if (file != 8)
                throw new FormatException($"Rank {rank} contains {file} files instead of 8.");
        }

        return squares;
    }

    public static IReadOnlyList<string> ChangedSquares(string prev, string curr)
    {
        var previous = PlacementToSquares(prev);
        var current = PlacementToSquares(curr);

        return previous
            .Where(square => current[square.Key] != square.Value)
            .Select(square => square.Key)
            .ToArray();
    }

    private static void AddSquare(Dictionary<string, char?> squares, int file, int rank, char? piece)
    {
        if (file is < 0 or > 7)
            throw new FormatException($"Rank {rank} contains more than 8 files.");

        string square = $"{(char)('a' + file)}{rank}";
        squares.Add(square, piece);
    }

    private static string PlacementFromFen(string fen)
    {
        var fields = SplitFen(fen);
        if (fields.Length == 0 || string.IsNullOrWhiteSpace(fields[0]))
            throw new FormatException("FEN has no placement field.");

        return fields[0];
    }

    private static string[] SplitFen(string fen)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fen);
        return fen.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    private static char OppositeSide(char side) =>
        side switch
        {
            'w' => 'b',
            'b' => 'w',
            _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown side."),
        };

    private static string NormalizeCastling(string castling) =>
        string.IsNullOrWhiteSpace(castling) ? "-" : castling;

    private static string NormalizeEnPassant(string? enPassant) =>
        enPassant is [>= 'a' and <= 'h', '3' or '6'] ? enPassant : "-";

    private static bool EnPassantAppliesToMover(string enPassant, char mover) =>
        enPassant is [_, var rank]
        && ((mover == 'w' && rank == '6') || (mover == 'b' && rank == '3'));
}

/// <summary>
/// Facts about a confirmed single-move placement transition, used by
/// <see cref="GameState"/> to maintain FEN clocks and the en passant square.
/// </summary>
public sealed record PlacementTransition(
    bool IsCapture,
    bool IsPawnMove,
    string? EnPassantTarget);
