// The global shortcut that shows or hides PCC from anywhere (Settings > Shortcut).
// Uses Electron's way of writing shortcuts ("CommandOrControl+Shift+Space"), because that's
// what the dashboard saves and shows. Windows refuses a shortcut another app already owns:
// Register() then returns false and the old one stays.
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Pcc.App.Platform;

public sealed class Hotkey : IDisposable
{
    const int WM_HOTKEY = 0x0312, ID = 0x5043;   // "PC"
    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    readonly HwndSource _window;
    bool _registered;
    public string Current { get; private set; } = "";
    public event Action? Pressed;

    public Hotkey()
    {
        // a message-only window to receive WM_HOTKEY
        _window = new HwndSource(new HwndSourceParameters("PCC hotkey") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0 });
        _window.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == WM_HOTKEY && w.ToInt32() == ID) { Pressed?.Invoke(); handled = true; }
            return IntPtr.Zero;
        });
    }

    public bool Register(string accelerator)
    {
        if (!TryParse(accelerator, out var mods, out var vk)) return false;
        if (_registered) { UnregisterHotKey(_window.Handle, ID); _registered = false; }
        if (RegisterHotKey(_window.Handle, ID, mods | MOD_NOREPEAT, vk)) { _registered = true; Current = accelerator; return true; }
        // put the old one back
        if (Current != "" && TryParse(Current, out var m0, out var v0)) _registered = RegisterHotKey(_window.Handle, ID, m0 | MOD_NOREPEAT, v0);
        return false;
    }

    public void Unregister()
    {
        if (_registered) UnregisterHotKey(_window.Handle, ID);
        _registered = false; Current = "";
    }

    public static bool TryParse(string accelerator, out uint mods, out uint vk)
    {
        mods = 0; vk = 0;
        if (string.IsNullOrWhiteSpace(accelerator)) return false;
        var parts = accelerator.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var p in parts.Take(parts.Length - 1))
        {
            switch (p.ToLowerInvariant())
            {
                case "commandorcontrol": case "cmdorctrl": case "control": case "ctrl": case "command": case "cmd": mods |= MOD_CONTROL; break;
                case "alt": case "option": case "altgr": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "super": case "meta": case "win": mods |= MOD_WIN; break;
                default: return false;
            }
        }
        string k = parts[^1];
        Key key = k.ToLowerInvariant() switch
        {
            "space" => Key.Space, "tab" => Key.Tab, "enter" or "return" => Key.Enter, "esc" or "escape" => Key.Escape,
            "backspace" => Key.Back, "delete" or "del" => Key.Delete, "insert" => Key.Insert, "home" => Key.Home, "end" => Key.End,
            "pageup" => Key.PageUp, "pagedown" => Key.PageDown, "up" => Key.Up, "down" => Key.Down, "left" => Key.Left, "right" => Key.Right,
            "plus" => Key.OemPlus, "-" => Key.OemMinus, "=" => Key.OemPlus, "," => Key.OemComma, "." => Key.OemPeriod, "/" => Key.OemQuestion,
            "`" => Key.OemTilde, ";" => Key.OemSemicolon, "'" => Key.OemQuotes, "[" => Key.OemOpenBrackets, "]" => Key.OemCloseBrackets, "\\" => Key.OemPipe,
            _ when k.Length == 1 && char.IsLetter(k[0]) => Enum.Parse<Key>(k.ToUpperInvariant()),
            _ when k.Length == 1 && char.IsDigit(k[0]) => Enum.Parse<Key>("D" + k),
            _ when k.Length >= 2 && (k[0] == 'F' || k[0] == 'f') && int.TryParse(k[1..], out var n) && n is >= 1 and <= 24 => Enum.Parse<Key>("F" + n),
            _ => Key.None,
        };
        if (key == Key.None) return false;
        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        return mods != 0 || key is >= Key.F1 and <= Key.F24;
    }

    public void Dispose() { Unregister(); _window.Dispose(); }
}
