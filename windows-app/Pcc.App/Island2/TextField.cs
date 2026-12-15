// A one-line text box for the new island (it draws with Skia, so it has no WPF TextBox): typing, caret,
// Left/Right/Home/End, Backspace/Delete (Ctrl = a whole word), Ctrl+V / Ctrl+A. Runs on the island thread.
using System;
using SkiaSharp;

namespace Pcc.App.Island2;

enum FieldKey { None, Changed, Enter, Escape }

sealed class TextField
{
    public string Text { get; private set; } = "";
    public int MaxLength = 500;
    int _caret;
    float _scroll;
    double _blinkFrom;

    public void Clear() { Text = ""; _caret = 0; _scroll = 0; }
    public void Restart(double now) => _blinkFrom = now;

    public void Insert(string s)
    {
        s = s.Replace("\r", "").Replace("\n", " ").Replace("\t", " ");
        if (s.Length == 0) return;
        int room = MaxLength - Text.Length;
        if (room <= 0) return;
        if (s.Length > room) s = s[..room];
        Text = Text.Insert(_caret, s);
        _caret += s.Length;
    }

    /// <summary>WM_CHAR: printable characters (control characters come through Key).</summary>
    public FieldKey Char(char c)
    {
        if (c < 32 || c == 127) return FieldKey.None;
        Insert(c.ToString());
        return FieldKey.Changed;
    }

    /// <summary>WM_KEYDOWN with the virtual key and modifiers.</summary>
    public FieldKey Key(int vk, bool ctrl)
    {
        switch (vk)
        {
            case 0x0D: return FieldKey.Enter;
            case 0x1B: return FieldKey.Escape;
            case 0x08:   // Backspace
                if (_caret == 0) return FieldKey.None;
                { int from = ctrl ? WordLeft(_caret) : _caret - 1; Text = Text.Remove(from, _caret - from); _caret = from; }
                return FieldKey.Changed;
            case 0x2E:   // Delete
                if (_caret >= Text.Length) return FieldKey.None;
                { int to = ctrl ? WordRight(_caret) : _caret + 1; Text = Text.Remove(_caret, to - _caret); }
                return FieldKey.Changed;
            case 0x25: _caret = ctrl ? WordLeft(_caret) : Math.Max(0, _caret - 1); return FieldKey.Changed;
            case 0x27: _caret = ctrl ? WordRight(_caret) : Math.Min(Text.Length, _caret + 1); return FieldKey.Changed;
            case 0x24: _caret = 0; return FieldKey.Changed;
            case 0x23: _caret = Text.Length; return FieldKey.Changed;
            case 0x56 when ctrl:   // Ctrl+V
                try { if (System.Windows.Clipboard.GetText() is { Length: > 0 } t) Insert(t); } catch { }
                return FieldKey.Changed;
            case 0x41 when ctrl: _caret = Text.Length; return FieldKey.Changed;   // Ctrl+A: to the end (no selection)
        }
        return FieldKey.None;
    }

    int WordLeft(int i) { while (i > 0 && Text[i - 1] == ' ') i--; while (i > 0 && Text[i - 1] != ' ') i--; return i; }
    int WordRight(int i) { while (i < Text.Length && Text[i] == ' ') i++; while (i < Text.Length && Text[i] != ' ') i++; return i; }

    /// <summary>Draws the text (or the hint) in r, scrolled so the caret stays in view; caret blinks while focused.</summary>
    public void Draw(Kit k, SKCanvas c, SKRect r, float alpha, string hint, bool focused, double now)
    {
        float baseY = r.MidY + 4.5f;
        c.Save();
        c.ClipRect(r);
        if (Text.Length == 0)
        {
            k.Text(c, k.Ellipsize(hint, k.Body, r.Width), r.Left, baseY, SKTextAlign.Left, k.Body, Kit.T(110, alpha));
            _scroll = 0;
        }
        else
        {
            float caretX = k.Measure(k.Body, Text[.._caret]);
            if (caretX - _scroll > r.Width - 2) _scroll = caretX - r.Width + 2;
            if (caretX - _scroll < 0) _scroll = caretX;
            k.Text(c, Text, r.Left - _scroll, baseY, SKTextAlign.Left, k.Body, Kit.T(255, alpha));
        }
        if (focused && ((now - _blinkFrom) % 1.06) < 0.53)
        {
            float x = r.Left + (Text.Length == 0 ? 0 : k.Measure(k.Body, Text[.._caret]) - _scroll);
            k.FillP.Color = Kit.T(255, alpha);
            c.DrawRect(SKRect.Create(MathF.Round(x), r.MidY - 8, 1.5f, 16), k.FillP);
        }
        c.Restore();
        if (focused) k.Animating = true;
    }
}
