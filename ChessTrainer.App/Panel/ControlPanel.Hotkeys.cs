using static ChessTrainer.App.Panel.Ui;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using ChessTrainer.Core.Config;

namespace ChessTrainer.App.Panel;

public partial class ControlPanel
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private readonly Dictionary<int, HotkeyAction> _registered = new();
    private HwndSource? _source;
    private string? _hintKey;

    private void RegisterHotkeys()
    {
        var handle = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(handle);
        _source.AddHook(HotkeyHook);

        foreach (var (action, text, key, conflict) in Hotkey.Bindings(_config))
        {
            int id = (int)action + 1;
            if (conflict)
            {
                AppendStatus(T($"{action} hotkey disabled. {text} is already assigned.", $"{text} zaten atanmış. İkinci atama devre dışı."));
                continue;
            }

            if (!RegisterHotKey(handle, id, key.Modifiers | ModNoRepeat, key.Key))
            {
                int error = Marshal.GetLastWin32Error();
                AppendStatus(T($"Could not register {text} for {action} (Windows error {error}).",
                    $"{text} atanamadı (Windows hatası {error})."));
                continue;
            }

            _registered.Add(id, action);
        }
        UpdateHotkeyTips();
    }

    private void UpdateHotkeyTips()
    {
        string Tip(string label, HotkeyAction action, string key) =>
            _registered.ContainsValue(action) ? $"{label} ({key})" : label;

        _hintKey = _registered.ContainsValue(HotkeyAction.Hint) ? _config.HotkeyHint : null;
        HintButton.ToolTip = Tip(T("Next hint", "Sonraki ipucu"), HotkeyAction.Hint, _config.HotkeyHint);
        HideButton.ToolTip = Tip(T("Hide hints", "İpuçlarını gizle"), HotkeyAction.Hide, _config.HotkeyHide);
        StartButton.ToolTip = StopButton.ToolTip = Tip(T("Start or stop", "Başlat veya durdur"),
            HotkeyAction.StartStop, _config.HotkeyStartStop);
        BetterButton.ToolTip = Tip(T("Show better move", "Daha iyi hamleyi göster"),
            HotkeyAction.BetterMove, _config.HotkeyBetterMove);
        if (_lastHint is not null)
            RenderHint(_lastHint);
    }

    private void UnregisterHotkeys()
    {
        if (_source is null)
            return;

        foreach (int id in _registered.Keys)
            UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
        _source.RemoveHook(HotkeyHook);
        _source = null;
    }

    private nint HotkeyHook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != WmHotkey || !_registered.TryGetValue((int)wParam, out var action))
            return 0;

        handled = true;
        if (_busy || _controller?.IsStarting == true || ComponentDispatcher.IsThreadModal || !IsWindowEnabled(hwnd))
            return 0;

        switch (action)
        {
            case HotkeyAction.Hint:
                _presenter.NextHint();
                break;
            case HotkeyAction.Hide:
                _presenter.Hide();
                break;
            case HotkeyAction.StartStop:
                if (GuideOpen)
                    break;
                RunExclusive(_controller?.IsRunning == true ? StopAnalysisAsync : StartAnalysis);
                break;
            case HotkeyAction.BetterMove:
                RevealBetterMove();
                break;
        }
        return 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(nint hwnd);
}
