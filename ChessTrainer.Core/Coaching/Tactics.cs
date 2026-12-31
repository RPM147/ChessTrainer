using ChessTrainer.Core.Chess;

namespace ChessTrainer.Core.Coaching;

public enum Motif { Fork, Pin, Skewer }

public sealed record Tactic(Motif Kind, string Description);

/// <summary>Immediate attacks by the piece on its destination square. No claim of a forced material win.</summary>
internal static class Tactics
{
    private static readonly (int File, int Rank)[] Rays =
        [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];
    private static readonly (int File, int Rank)[] Knight =
        [(1, 2), (-1, 2), (1, -2), (-1, -2), (2, 1), (-2, 1), (2, -1), (-2, -1)];

    internal static int Value(char piece) => char.ToLowerInvariant(piece) switch
    {
        'k' => 100, 'q' => 9, 'r' => 5, 'n' or 'b' => 3, 'p' => 1, _ => 0
    };

    internal static string Name(char piece) => char.ToLowerInvariant(piece) switch
    {
        'k' => "king", 'q' => "queen", 'r' => "rook", 'b' => "bishop", 'n' => "knight", _ => "pawn"
    };

    internal static IReadOnlyList<Tactic> Find(string placement, string square)
    {
        var board = GameLogic.PlacementToSquares(placement);
        if (board[square] is not char piece)
            return [];

        char kind = char.ToLowerInvariant(piece);
        bool white = char.IsUpper(piece);
        bool sliding = kind is 'q' or 'r' or 'b';
        var attacks = new List<string>();
        var tactics = new List<Tactic>();
        foreach (var (dx, dy) in kind == 'n' ? Knight : Rays)
        {
            bool diagonal = dx != 0 && dy != 0;
            if (kind == 'b' && !diagonal || kind == 'r' && diagonal ||
                kind == 'p' && (!diagonal || dy != (white ? 1 : -1)))
                continue;

            char? front = null;
            string? target = null;
            for (int distance = 1; distance <= (sliding ? 7 : 1); distance++)
            {
                string at = $"{(char)(square[0] + dx * distance)}{(char)(square[1] + dy * distance)}";
                if (!board.TryGetValue(at, out var occupant))
                    break;
                if (occupant is not char enemy)
                    continue;
                if (char.IsUpper(enemy) == white)
                    break;

                string label = $"{Name(enemy)} on {at}";
                if (front is null)
                {
                    front = enemy;
                    target = label;
                    if (Value(enemy) >= 3)
                        attacks.Add(label);
                    continue;
                }

                // Only the first two pieces on a ray can participate. Equal
                // targets do not establish a direction for a pin or skewer.
                if (Value(front.Value) < Value(enemy))
                    tactics.Add(new(Motif.Pin, $"The {Name(piece)} on {square} pins the {target} to the {label}."));
                else if (Value(front.Value) > Value(enemy) && Value(enemy) >= 3)
                    tactics.Add(new(Motif.Skewer, $"The {Name(piece)} on {square} attacks the {target} with the {label} behind it."));
                break;
            }
        }
        if (attacks.Count >= 2)
            tactics.Insert(0, new(Motif.Fork,
                $"The {Name(piece)} on {square} attacks the {attacks[0]} and the {attacks[1]} at once."));
        return tactics;
    }
}
