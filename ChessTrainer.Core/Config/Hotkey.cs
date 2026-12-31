using System.Globalization;

namespace ChessTrainer.Core.Config;

public enum HotkeyAction { Hint, Hide, StartStop, BetterMove }

/// <summary>Modifier bits and virtual keys used by RegisterHotKey.</summary>
public readonly record struct Hotkey(uint Modifiers, uint Key)
{
    public static string Normalize(string? text, string fallback) =>
        text is not null && (string.IsNullOrWhiteSpace(text) || TryParse(text, out _))
            ? text.Trim()
            : fallback;

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.ToUpperInvariant().Split('+', StringSplitOptions.TrimEntries);
        uint modifiers = 0;
        foreach (string part in parts[..^1])
        {
            uint flag = part switch
            {
                "ALT" => 1,
                "CTRL" => 2,
                "SHIFT" => 4,
                "WIN" => 8,
                _ => 0,
            };
            if (flag == 0 || (modifiers & flag) != 0)
                return false;
            modifiers |= flag;
        }

        string key = parts[^1];
        if (key is ['F', >= '1' and <= '9', ..]
            && int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            && number <= 24)
            hotkey = new(modifiers, (uint)(0x70 + number - 1));
        else if (modifiers != 0 && key is [>= 'A' and <= 'Z' or >= '0' and <= '9'])
            hotkey = new(modifiers, key[0]);
        else
            return false;

        return true;
    }

    public static IEnumerable<(HotkeyAction Action, string Text, Hotkey Key, bool Conflict)> Bindings(AppConfig config)
    {
        var used = new HashSet<Hotkey>();
        foreach (var (action, text) in new[]
        {
            (HotkeyAction.Hint, config.HotkeyHint),
            (HotkeyAction.Hide, config.HotkeyHide),
            (HotkeyAction.StartStop, config.HotkeyStartStop),
            (HotkeyAction.BetterMove, config.HotkeyBetterMove),
        })
        {
            if (TryParse(text, out var key))
                yield return (action, text, key, !used.Add(key));
        }
    }

    public static bool ValidSet(params string[] texts)
    {
        var keys = new HashSet<Hotkey>();
        return texts.All(text => string.IsNullOrWhiteSpace(text) ||
            (TryParse(text, out var key) && keys.Add(key)));
    }
}
