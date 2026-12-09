// PCC's tray icon: left-click shows or hides PCC; right-click opens the menu, which is built
// fresh each time so it always offers the right things (like Electron PCC's tray menu).
// It also shows PCC's notifications (Windows turns these into its usual toasts).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Forms = System.Windows.Forms;

namespace Pcc.App.Platform;

public sealed class Tray : IDisposable
{
    public abstract record Item;
    public sealed record Action(string Label, System.Action Run, bool Checked = false, bool Enabled = true) : Item;
    public sealed record Separator : Item;

    readonly Forms.NotifyIcon _icon;
    readonly Forms.ContextMenuStrip _menu = new();
    readonly Func<IEnumerable<Item>> _build;
    System.Action? _onBalloonClick;

    public event System.Action? Clicked;

    /// <summary>The hover text (Windows allows up to 127 characters).</summary>
    public string Tooltip { set => _icon.Text = value.Length > 127 ? value[..127] : value; }

    public Tray(string tooltip, Func<IEnumerable<Item>> buildMenu)
    {
        _build = buildMenu;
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

    void Rebuild()
    {
        _menu.Items.Clear();
        foreach (var item in _build())
        {
            if (item is Separator) { _menu.Items.Add(new Forms.ToolStripSeparator()); continue; }
            if (item is Action a)
            {
                var mi = new Forms.ToolStripMenuItem(a.Label) { Checked = a.Checked, Enabled = a.Enabled };
                mi.Click += (_, _) => a.Run();
                _menu.Items.Add(mi);
            }
        }
    }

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
}
