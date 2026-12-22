// PCC's tray icon: left-click shows or hides PCC; right-click opens the menu, which is built
// fresh each time so it always offers the right things (like Electron PCC's tray menu).
// The menu is drawn in PCC's own colours (the dashboard sends them with setTrayLook), with
// rounded corners, roomy rows and a soft highlight, instead of Windows' plain white menu.
// It also shows PCC's notifications (Windows turns these into its usual toasts).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace Pcc.App.Platform;

public sealed class Tray : IDisposable
{
    public abstract record Item;
    public sealed record Action(string Label, System.Action Run, bool Checked = false, bool Enabled = true) : Item;
    public sealed record Separator : Item;

    /// <summary>The colours the menu is drawn in.</summary>
    public sealed record Look(Color Bg, Color Ink, Color Muted, Color Accent, Color Line, bool Dark)
    {
        public static Look Default(bool dark) => dark
            ? new(Color.FromArgb(0x14, 0x17, 0x1D), Color.FromArgb(0xE8, 0xEC, 0xF2), Color.FromArgb(0x8A, 0x93, 0xA3), Color.FromArgb(0x9E, 0xC1, 0xFF), Color.FromArgb(0x2A, 0x2F, 0x38), true)
            : new(Color.FromArgb(0xFB, 0xFC, 0xFD), Color.FromArgb(0x1A, 0x22, 0x30), Color.FromArgb(0x6B, 0x76, 0x86), Color.FromArgb(0x3B, 0x6F, 0xD8), Color.FromArgb(0xE3, 0xE7, 0xEC), false);
    }

    readonly Forms.NotifyIcon _icon;
    readonly Forms.ContextMenuStrip _menu = new();
    readonly Func<IEnumerable<Item>> _build;
    readonly MoonRenderer _renderer;
    System.Action? _onBalloonClick;

    public event System.Action? Clicked;

    /// <summary>The hover text (Windows allows up to 127 characters).</summary>
    public string Tooltip { set => _icon.Text = value.Length > 127 ? value[..127] : value; }

    public Tray(string tooltip, Func<IEnumerable<Item>> buildMenu, bool dark = true)
    {
        _build = buildMenu;
        _renderer = new MoonRenderer(Look.Default(dark));
        _menu.Renderer = _renderer;
        _menu.ShowImageMargin = true;
        _menu.ShowCheckMargin = false;
        _menu.Padding = new Forms.Padding(4, 6, 4, 6);
        _menu.DropShadowEnabled = true;
        _menu.Font = MenuFont(10f);
        _menu.HandleCreated += (_, _) => RoundCorners(_menu.Handle);
        ApplyColours();

        var ico = Path.Combine(AppContext.BaseDirectory, "pcc.ico");
        _icon = new Forms.NotifyIcon
        {
            Icon = File.Exists(ico) ? new Icon(ico, 32, 32) : SystemIcons.Application,
            Text = tooltip,
            ContextMenuStrip = _menu,
        };
        _menu.Opening += (_, _) => Rebuild();
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Clicked?.Invoke(); };
        _icon.BalloonTipClicked += (_, _) => { var a = _onBalloonClick; _onBalloonClick = null; a?.Invoke(); };
        Rebuild();
        _icon.Visible = true;
    }

    /// <summary>New colours from the dashboard (its theme and moon colour).</summary>
    public void SetLook(Look look)
    {
        _renderer.Look = look;
        ApplyColours();
        _menu.Invalidate();
    }

    void ApplyColours()
    {
        _menu.BackColor = _renderer.Look.Bg;
        _menu.ForeColor = _renderer.Look.Ink;
    }

    void Rebuild()
    {
        _menu.Items.Clear();
        foreach (var item in _build())
        {
            if (item is Separator) { _menu.Items.Add(new Forms.ToolStripSeparator { Margin = new Forms.Padding(0, 3, 0, 3) }); continue; }
            if (item is Action a)
            {
                // A disabled row is a section heading (like "Performance"): small and quiet.
                var heading = !a.Enabled;
                var mi = new Forms.ToolStripMenuItem(a.Label)
                {
                    Checked = a.Checked,
                    Enabled = a.Enabled,
                    Padding = heading ? new Forms.Padding(2, 2, 18, 0) : new Forms.Padding(2, 6, 18, 6),
                    Font = heading ? MenuFont(8.5f) : _menu.Font,
                    Tag = heading ? "heading" : null,
                };
                mi.Click += (_, _) => a.Run();
                _menu.Items.Add(mi);
            }
        }
        // Wide enough to breathe.
        foreach (Forms.ToolStripItem it in _menu.Items) if (it is Forms.ToolStripMenuItem m) m.AutoSize = true;
        _menu.MinimumSize = new Size(230, 0);
    }

    static Font MenuFont(float size)
    {
        foreach (var name in new[] { "Segoe UI Variable Text", "Segoe UI" })
        {
            using var probe = new Font(name, size);
            if (probe.Name == name) return new Font(name, size);
        }
        return new Font(Forms.SystemInformation.MenuFont.FontFamily, size);
    }

    // Windows 11 rounds the menu's corners when asked (ignored on Windows 10).
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    static void RoundCorners(IntPtr hwnd)
    {
        try { int round = 2; DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int)); } catch { }
    }

    internal System.Drawing.Rectangle OpenForTest(Point at) { _menu.Show(at); return _menu.Bounds; }
    internal System.Drawing.Rectangle MenuBounds => _menu.Bounds;
    internal void CloseMenu() => _menu.Close();

    public void Notify(string title, string body, System.Action? onClick = null)
    {
        _onBalloonClick = onClick;
        _icon.ShowBalloonTip(5000, string.IsNullOrWhiteSpace(title) ? "PCC" : title, string.IsNullOrWhiteSpace(body) ? " " : body, Forms.ToolTipIcon.None);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }

    sealed class MoonRenderer : Forms.ToolStripRenderer
    {
        public Look Look;
        public MoonRenderer(Look look) { Look = look; }

        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(Look.Bg);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
        {
            using var p = new Pen(Look.Line);
            var r = e.AffectedBounds; r.Width -= 1; r.Height -= 1;
            e.Graphics.DrawRectangle(p, r);
        }

        protected override void OnRenderImageMargin(Forms.ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            using var path = Rounded(r, 8);
            using var b = new SolidBrush(Color.FromArgb(Look.Dark ? 40 : 30, Look.Accent));
            g.FillPath(b, path);
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            var heading = Equals(e.Item.Tag, "heading");
            e.TextColor = heading ? Look.Muted : e.Item.Enabled ? Look.Ink : Look.Muted;
            if (heading) e.TextFormat |= Forms.TextFormatFlags.VerticalCenter;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
        {
            // A small moon-coloured dot next to the chosen option.
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            int d = 8;
            using var b = new SolidBrush(Look.Accent);
            g.FillEllipse(b, r.X + (r.Width - d) / 2f, r.Y + (r.Height - d) / 2f, d, d);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var p = new Pen(Look.Line);
            e.Graphics.DrawLine(p, 12, y, e.Item.Width - 12, y);
        }

        protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Look.Muted;
            base.OnRenderArrow(e);
        }

        static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
