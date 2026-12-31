using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Board = global::Chess.ChessBoard;

namespace ChessTrainer.Core.Chess;

/// <summary>One standard chess game. Comments and side variations are not part of the replay.</summary>
public static class Pgn
{
    private const int MaxLength = 2_000_000;
    private static readonly Regex Token = new(
        """\G(?:\s+|\[(?<name>[A-Za-z][A-Za-z0-9_]*)\s+"(?<value>(?:[^"\\\r\n]|\\["\\])*)"\s*\]|\{[^}]*\}|;[^\r\n]*|\(|\)|\$\d+|\d+\.{1,3}|[^\s\[\](){};$]+)""",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static GameRecord Load(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var file = File.OpenRead(path);
        if (file.Length > MaxLength)
            throw new InvalidDataException("Select a PGN file up to 2 MB.");
        using var reader = new StreamReader(file, new UTF8Encoding(false, true));
        return Parse(reader.ReadToEnd(), cancellationToken);
    }

    public static void Save(GameRecord game, string path, bool overwrite = false)
    {
        string text = Write(game);
        string target = Path.GetFullPath(path);
        string temp = Path.Combine(Path.GetDirectoryName(target)!, Path.GetRandomFileName());
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream))
                writer.Write(text);
            File.Move(temp, target, overwrite);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    public static GameRecord Parse(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxLength)
            throw new FormatException("PGN is too large. Open a single game.");

        var tags = ImmutableDictionary.CreateBuilder<string, string>();
        var tokens = new List<string>();
        int depth = 0, offset = 0;
        text = text.TrimStart('\uFEFF');
        for (var match = Token.Match(text); match.Success; match = match.NextMatch())
        {
            cancellationToken.ThrowIfCancellationRequested();
            offset += match.Length;
            string token = match.Value;
            if (char.IsWhiteSpace(token[0]) || token[0] is '{' or ';' or '$')
                continue;
            if (token == "(") { depth++; continue; }
            if (token == ")")
            {
                if (--depth < 0)
                    throw new FormatException("Unexpected end of PGN variation.");
                continue;
            }
            if (depth > 0)
                continue;
            if (token[0] == '[')
            {
                if (tokens.Count != 0)
                    throw new FormatException("Open one PGN game at a time.");
                string name = match.Groups["name"].Value;
                if (!tags.TryAdd(name, Regex.Unescape(match.Groups["value"].Value)))
                    throw new FormatException($"Duplicate PGN tag {name}.");
                continue;
            }
            if (token == "..." || (char.IsDigit(token[0]) && token.EndsWith('.')))
                continue;
            if (tokens.Count >= 4097 || token.Length > 32)
                throw new FormatException("Expected one game with up to 4096 moves by individual players.");
            tokens.Add(token);
        }
        if (depth != 0 || offset != text.Length || tokens.Count == 0)
            throw new FormatException("Malformed or empty PGN.");

        if (tags.TryGetValue("Variant", out string? variant)
            && !variant.Equals("Standard", StringComparison.OrdinalIgnoreCase)
            && !variant.Equals("From Position", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Only standard chess is supported.");
        if (tags.TryGetValue("SetUp", out var setup) && setup != (tags.ContainsKey("FEN") ? "1" : "0"))
            throw new FormatException("SetUp and FEN do not agree.");
        string start = tags.GetValueOrDefault("FEN", GameRecord.StandardStart);
        if (!GameLogic.ValidSetup(start))
            throw new FormatException("Invalid starting FEN.");

        string? result = tags.GetValueOrDefault("Result");
        if (result == "*")
            result = null;
        if (IsResult(tokens[^1]))
        {
            string marker = tokens[^1];
            if (marker != "*")
            {
                if (result is not null && result != marker)
                    throw new FormatException("Result tag and final PGN marker disagree.");
                result = marker;
            }
            tokens.RemoveAt(tokens.Count - 1);
        }
        if (tokens.Count > 4096 || result is not null && !IsResult(result))
            throw new FormatException("Invalid PGN length or result.");

        var board = Board.LoadFromFen(start, global::Chess.AutoEndgameRules.None);
        var moves = ImmutableList.CreateBuilder<HistoryMove>();
        string fen = start;
        foreach (string raw in tokens)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string san = raw.TrimEnd('!', '?').Replace('0', 'O');
            // Match the complete SAN token against legal moves. A permissive PGN
            // reader could silently skip an invalid token and change the game.
            var move = board.Moves(allowAmbiguousCastle: false, generateSan: true)
                .SingleOrDefault(m => m.San == san || GameLogic.StandardSan(m.San).TrimEnd('+', '#') == san);
            if (move is null || !board.Move(move))
                throw new FormatException($"Illegal or ambiguous move at ply {moves.Count + 1} ({raw}).");

            string uci = GameLogic.Uci(move);
            string next = board.ToFen();
            moves.Add(new HistoryMove(new PlayedMove(fen, uci, next, fen.Split(' ')[1][0]), GameLogic.StandardSan(move.San)));
            fen = next;
        }
        string terminal = GameRecord.BoardResult(fen);
        if (terminal != "*" && result is not null && result != terminal)
            throw new FormatException("Result does not match the terminal board.");
        return new GameRecord(start) { Tags = tags.ToImmutable(), Moves = moves.ToImmutable(), Result = result ?? terminal };
    }

    private static bool IsResult(string token) => token is "1-0" or "0-1" or "1/2-1/2" or "*";

    public static string Write(GameRecord game)
    {
        var output = new StringBuilder();
        void Tag(string key, string value)
        {
            string escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
            output.AppendLine($"[{key} \"{escaped}\"]");
        }

        string[] roster = ["Event", "Site", "Date", "Round", "White", "Black", "Result"];
        foreach (string key in roster)
            Tag(key, key == "Result" ? game.Result : game.Tags.GetValueOrDefault(key, key == "Date" ? "????.??.??" : "?"));
        if (game.StartFen != GameRecord.StandardStart)
        {
            Tag("SetUp", "1");
            Tag("FEN", game.StartFen);
        }
        foreach (var (key, value) in game.Tags.OrderBy(t => t.Key, StringComparer.Ordinal))
            if (!roster.Contains(key) && key is not ("FEN" or "SetUp"))
                Tag(key, value);
        output.AppendLine();

        int column = 0;
        foreach (var token in game.Moves.Select((m, i) => i == 0 || m.Move.Side == 'w' ? m.Numbered : m.San)
                     .Append(game.Result))
        {
            if (column + token.Length + 1 > 79)
            {
                output.AppendLine();
                column = 0;
            }
            if (column > 0)
            {
                output.Append(' ');
                column++;
            }
            output.Append(token);
            column += token.Length;
        }
        return output.AppendLine().ToString();
    }
}
