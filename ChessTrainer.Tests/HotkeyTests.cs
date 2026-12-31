using ChessTrainer.Core.Config;

namespace ChessTrainer.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+F7", 2, 0x76)]
    [InlineData("F1", 0, 0x70)]
    [InlineData("f24", 0, 0x87)]
    [InlineData("Shift + Ctrl + i", 6, 'I')]
    [InlineData("Alt+0", 1, '0')]
    [InlineData("win+9", 8, '9')]
    public void Parses_modifiers_and_virtual_key(string text, int modifiers, int key)
    {
        Assert.True(Hotkey.TryParse(text, out var result));
        Assert.Equal(new Hotkey((uint)modifiers, (uint)key), result);
    }

    [Theory]
    [InlineData("F0")]
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+F01")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("a")]
    [InlineData("9")]
    [InlineData("Ctrl+")]
    [InlineData("Shift++X")]
    [InlineData("Shift+Enter")]
    [InlineData("Meta+K")]
    [InlineData("Ctrl+X+Q")]
    [InlineData(null)]
    public void Invalid_text_uses_default(string? text)
    {
        Assert.False(Hotkey.TryParse(text, out _));
        Assert.Equal("Ctrl+F8", Hotkey.Normalize(text, "Ctrl+F8"));
    }

    [Fact]
    public void Blank_disables_and_duplicate_loses_to_first_action()
    {
        var config = new AppConfig { HotkeyBetterMove = "", HotkeyHint = " ", HotkeyHide = "ctrl+Shift+B", HotkeyStartStop = "shift+CTRL+b" };
        var bindings = Hotkey.Bindings(ConfigStore.Normalize(config)).ToArray();
        Assert.Equal([HotkeyAction.Hide, HotkeyAction.StartStop], bindings.Select(b => b.Action));
        Assert.False(bindings[0].Conflict);
        Assert.True(bindings[1].Conflict);
    }

    [Fact]
    public void Better_move_has_last_priority_even_after_fallback()
    {
        var config = ConfigStore.Normalize(new AppConfig { HotkeyStartStop = "CTRL+f6", HotkeyBetterMove = "bad" });
        var binding = Hotkey.Bindings(config).Last();
        Assert.Equal(HotkeyAction.BetterMove, binding.Action);
        Assert.Equal("Ctrl+F6", binding.Text);
        Assert.True(binding.Conflict);
    }

    [Fact]
    public void Conflicts_are_checked_after_fallback()
    {
        var config = ConfigStore.Normalize(new AppConfig { HotkeyHint = "bad", HotkeyHide = "CTRL+f7" });
        Assert.Equal([false, true, false, false], Hotkey.Bindings(config).Select(b => b.Conflict));
    }
}
