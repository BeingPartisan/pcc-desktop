// PCC's own Start (opt-in with PCC's taskbar, like NotchPixel's): opened by the bar's Start button and the
// Windows key. A dark rounded panel above the bar (600 x 640, NotchPixel's numbers): search at the top,
// your pinned apps in a grid of six, every app under "All apps", and you and the power button at the bottom.
// Right-click an app to pin it to Start or the taskbar. With it off, Windows' own Start opens as before.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Pcc.App.Platform;
using Pcc.Core;

namespace Pcc.App.Taskbar;

/// <summary>An app in Start: its name and what opens it (a file, or an app id from Windows' app list).</summary>
internal sealed record StartApp(string Name, string Path);

internal sealed class StartMenu : Window
{
    const double W = 600, H = 640;
    static readonly Brush Fill = Frozen(new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0C)));
    static readonly Brush Edge = Frozen(new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)));
    static readonly Brush Field = Frozen(new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)));
    static readonly Brush Hot = Frozen(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)));
    static readonly Brush Text = Frozen(new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)));
    static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)));
    static Brush Frozen(Brush b) { b.Freeze(); return b; }

    readonly SettingsStore _settings;
    readonly Log _log;
    readonly Func<List<string>> _seed;          // the first pins: the taskbar's
    readonly TextBox _search;
    readonly TextBlock _hint;
    readonly ContentControl _body;
    readonly Border _panel;
    IntPtr _hwnd;
    static List<StartApp> _apps = [];
    static bool _loading;
    List<string> _pins;
    readonly List<(Border Row, StartApp App)> _rows = [];
    int _sel;
    string _view = "pinned";
    DateTime _hiddenAt;
    Brush _accent = Frozen(new SolidColorBrush(Color.FromArgb(70, 0x8A, 0xB4, 0xF8)));

    /// <summary>"Pin to the taskbar" from an app's menu.</summary>
    public event Action<StartApp>? PinToTaskbar;
    public Func<string, bool>? OnTaskbar;

    public StartMenu(SettingsStore settings, Log log, Func<List<string>> seed)
    {
        _settings = settings; _log = log; _seed = seed;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "PCC Start";
        FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Geist, Segoe UI Variable Text, Segoe UI");
        Foreground = Text;
        Width = W; Height = H; Left = -10000; Top = -10000;
        _pins = _settings.Get<List<string>?>("startPins", null) ?? [];

        // Search
        _search = new TextBox
        {
            Background = Brushes.Transparent, Foreground = Text, CaretBrush = Text, BorderThickness = new Thickness(0),
            FontSize = 14, Padding = new Thickness(40, 9, 14, 9), VerticalContentAlignment = VerticalAlignment.Center,
        };
        _search.TextChanged += (_, _) => { _hint!.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Render(); };
        _search.PreviewKeyDown += OnKey;
        _hint = new TextBlock { Text = "Search apps", Foreground = Dim, FontSize = 14, Margin = new Thickness(46, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var glass = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Foreground = Dim, Margin = new Thickness(15, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        var field = new Border { CornerRadius = new CornerRadius(19), Background = Field, BorderBrush = Edge, BorderThickness = new Thickness(1), Child = new Grid { Children = { _search, _hint, glass } } };

        _body = new ContentControl { Margin = new Thickness(0, 16, 0, 0) };

        // You and the power button
        string user = UserName();
        var avatar = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Hot, BorderBrush = Edge, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = user.Length > 0 ? user[..1].ToUpperInvariant() : "?", FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        var me = new StackPanel { Orientation = Orientation.Horizontal, Children = { avatar, new TextBlock { Text = user, FontSize = 13, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } } };
        var power = Button("", PowerMenu, icon: true);
        power.ToolTip = "Power";
        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 12), LastChildFill = false };
        DockPanel.SetDock(power, Dock.Right);
        foot.Children.Add(me); foot.Children.Add(power);
        var line = new Border { Height = 1, Background = Edge, Margin = new Thickness(-24, 0, -24, 0) };

        var grid = new Grid { Margin = new Thickness(24, 22, 24, 0) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_body, 1); Grid.SetRow(line, 2); Grid.SetRow(foot, 3);
        grid.Children.Add(field); grid.Children.Add(_body); grid.Children.Add(line); grid.Children.Add(foot);

        _panel = new Border { CornerRadius = new CornerRadius(16), Background = Fill, BorderBrush = Edge, BorderThickness = new Thickness(1), Child = grid, Opacity = 0 };
        Content = _panel;
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        PccMenu.Crisp(this);

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            Native.SetExStyle(_hwnd, Native.WS_EX_TOOLWINDOW, 0);
        };
        Deactivated += (_, _) => HideNow();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { HideNow(); e.Handled = true; } };
        LoadApps(null);
    }

    public bool Open => IsVisible;
    public void SetAccent(Color c) { var b = new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B)); b.Freeze(); _accent = b; }

    /// <summary>Opens (or closes, if open) above the bar: its left edge and top, in screen pixels.</summary>
    public void Toggle(Rect bar)
    {
        if (IsVisible) { HideNow(); return; }
        if ((DateTime.Now - _hiddenAt).TotalMilliseconds < 250) return;   // the click that just closed it
        var m = PreviewWindow.ScreenAt(bar.X + bar.Width / 2, bar.Y - 1);
        if (m == null) return;
        double k = m.Scale;
        int pw = (int)Math.Ceiling(W * k), ph = (int)Math.Ceiling(H * k);
        int px = (int)Math.Clamp(bar.X, m.Bounds.Left + 8 * k, m.Bounds.Right - 8 * k - pw);
        int py = (int)Math.Max(m.Bounds.Top + 8 * k, Math.Round(bar.Y - 8 * k) - ph);
        _search.Text = "";
        _view = "pinned";
        Render();
        if (!IsVisible) Show();
        if (_hwnd != IntPtr.Zero) Monitors.SetWindowPos(_hwnd, new IntPtr(-1), px, py, pw, ph, Monitors.SWP_SHOWWINDOW);
        ShellWindows.Activate(_hwnd);
        Activate();
        _search.Focus();
        Keyboard.Focus(_search);
        // NotchPixel's opening: up from a little lower while fading in.
        var t = new TranslateTransform();
        _panel.RenderTransform = t;
        var rise = new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(170)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        rise.Completed += (_, _) => _panel.RenderTransform = null;   // at rest on whole pixels: sharp text
        t.BeginAnimation(TranslateTransform.YProperty, rise);
        _panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        LoadApps(() => { if (IsVisible && _view != "pinned" || _search.Text.Length > 0) Render(); });
        _log.Info("taskbar", $"Start opened at {px},{py} ({_apps.Count} apps, {_pins.Count} pinned)");
    }

    public void HideNow()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.Now;
        _panel.BeginAnimation(OpacityProperty, null);
        _panel.Opacity = 0;
        Hide();
    }

    // ===== Apps =====

    // Every app in Windows' app list (Store apps too), read on a background thread.
    void LoadApps(Action? done)
    {
        if (_loading) return;
        _loading = true;
        var d = Dispatcher;
        var t = new Thread(() =>
        {
            var list = ReadApps();
            d.BeginInvoke(() => { _loading = false; if (list.Count > 0) _apps = list; done?.Invoke(); });
        }) { IsBackground = true, Name = "PCC Start apps" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    static List<StartApp> ReadApps()
    {
        var list = new List<StartApp>();
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return list;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            foreach (dynamic item in folder.Items())
            {
                try
                {
                    string name = item.Name, path = item.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                    list.Add(new StartApp(name, RealPath(path)));
                }
                catch { }
            }
            Marshal.ReleaseComObject(shell);
        }
        catch { }
        return list.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                   .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // "{known folder id}\Brave\brave.exe" → the real file, so it opens and pins like any program.
    static string RealPath(string p)
    {
        int end = p.IndexOf("}\\", StringComparison.Ordinal);
        if (!p.StartsWith('{') || end < 0 || !Guid.TryParse(p[1..end], out var id)) return p;
        try
        {
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var ptr) == 0)
            {
                string root = Marshal.PtrToStringUni(ptr) ?? "";
                Marshal.FreeCoTaskMem(ptr);
                string full = System.IO.Path.Combine(root, p[(end + 2)..]);
                if (File.Exists(full)) return full;
            }
        }
        catch { }
        return p;
    }
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    List<StartApp> Pinned()
    {
        if (_settings.GetNode("startPins") == null) { _pins = _seed().Take(18).ToList(); SavePins(); }
        return _pins.Select(p => _apps.FirstOrDefault(a => Same(a.Path, p)) ?? new StartApp(ShellWindows.DisplayName(p), p))
                    .Where(a => a.Name.Length > 0).ToList();
    }

    bool IsPinned(StartApp a) => _pins.Any(p => Same(p, a.Path));
    void SavePins() => _settings.Set("startPins", _pins);
    static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    void Launch(StartApp a, bool admin = false)
    {
        HideNow();
        _log.Info("taskbar", "Start: open " + a.Name + (admin ? " as administrator" : ""));
        if (!admin) { ShellWindows.Launch(a.Path); return; }
        try { Process.Start(new ProcessStartInfo(File.Exists(a.Path) ? a.Path : @"shell:AppsFolder\" + a.Path) { UseShellExecute = true, Verb = "runas" }); }
        catch { }   // they said no to Windows' question
    }

    // ===== Drawing the three views: pinned, all apps, search =====

    void Render()
    {
        _rows.Clear();
        _sel = 0;
        string q = _search.Text.Trim();
        if (q.Length > 0) _body.Content = List("Best match", Matches(q), null, q);
        else if (_view == "all") _body.Content = List("All apps", _apps, Button("‹  Back", () => { _view = "pinned"; Render(); }), "");
        else _body.Content = PinnedView();
        Mark();
    }

    UIElement PinnedView()
    {
        var head = Header("Pinned", Button("All apps  ›", () => { _view = "all"; Render(); }));
        var pins = Pinned();
        var grid = new UniformGrid { Columns = 6, VerticalAlignment = VerticalAlignment.Top };
        foreach (var a in pins)
        {
            var icon = new Image { Width = 32, Height = 32, Source = ShellWindows.Icon(a.Path, 64) };
            var name = new TextBlock { Text = a.Name, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 32, Margin = new Thickness(0, 7, 0, 0) };
            var cell = Item(new StackPanel { Children = { icon, name } }, new Thickness(4, 10, 4, 8), a);
            cell.Margin = new Thickness(2);
            grid.Children.Add(cell);
        }
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        if (pins.Count == 0)
            dock.Children.Add(new TextBlock { Text = "Nothing pinned yet. Right-click an app under All apps to pin it here.", Foreground = Dim, FontSize = 12.5, Margin = new Thickness(4, 6, 4, 0), TextWrapping = TextWrapping.Wrap });
        else dock.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
        return dock;
    }

    UIElement List(string title, List<StartApp> apps, UIElement? right, string q)
    {
        var stack = new StackPanel();
        string letter = "";
        foreach (var a in apps)
        {
            if (q.Length == 0)
            {
                string l = char.IsLetter(a.Name[0]) ? char.ToUpperInvariant(a.Name[0]).ToString() : "#";
                if (l != letter) { letter = l; stack.Children.Add(new TextBlock { Text = l, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Dim, Margin = new Thickness(10, stack.Children.Count == 0 ? 0 : 10, 0, 4) }); }
            }
            var icon = new Image { Width = 24, Height = 24, Margin = new Thickness(0, 0, 12, 0) };
            var row = Item(new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, new TextBlock { Text = a.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center } } }, new Thickness(10, 7, 10, 7), a);
            _rows.Add((row, a));
            stack.Children.Add(row);
            var path = a.Path;
            Dispatcher.BeginInvoke(() => icon.Source = ShellWindows.Icon(path, 48), DispatcherPriority.Background);   // icons fill in after the list shows
        }
        var dock = new DockPanel();
        var head = Header(title, right);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        if (apps.Count == 0)
            dock.Children.Add(new TextBlock { Text = _apps.Count == 0 ? "Loading your apps…" : "Nothing by that name. Typo, maybe?", Foreground = Dim, FontSize = 12.5, Margin = new Thickness(4, 6, 4, 0) });
        else dock.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden });
        return dock;
    }

    // Names that start with it first, then a word that does, then anywhere in the name.
    List<StartApp> Matches(string q) =>
        _apps.Select(a => (a, s: a.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0
                                : a.Name.Split(' ', '-', '.').Any(w => w.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)) ? 1
                                : a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) ? 2 : 9))
             .Where(x => x.s < 9).OrderBy(x => x.s).ThenBy(x => x.a.Name.Length).Select(x => x.a).Take(40).ToList();

    UIElement Header(string title, UIElement? right)
    {
        var d = new DockPanel { Margin = new Thickness(4, 0, 4, 10), LastChildFill = false };
        var t = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        d.Children.Add(t);
        if (right != null) { DockPanel.SetDock(right, Dock.Right); d.Children.Add(right); }
        return d;
    }

    Border Item(UIElement content, Thickness pad, StartApp a)
    {
        var b = new Border { Child = content, Padding = pad, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = a.Name.Length > 14 ? a.Name : null };
        b.MouseEnter += (_, _) => { if (!IsSelected(b)) b.Background = Hot; };
        b.MouseLeave += (_, _) => { if (!IsSelected(b)) b.Background = Brushes.Transparent; };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Launch(a); };
        b.MouseRightButtonUp += (_, e) => { e.Handled = true; AppMenu(a); };
        return b;
    }

    Border Button(string text, Action run, bool icon = false)
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(icon ? 16 : 12), Padding = icon ? new Thickness(8) : new Thickness(12, 4, 12, 4), Background = Field, Cursor = Cursors.Hand,
            Child = new TextBlock { Text = text, FontSize = icon ? 14 : 12, FontFamily = icon ? new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") : FontFamily },
            VerticalAlignment = VerticalAlignment.Center,
        };
        b.MouseEnter += (_, _) => b.Background = Hot;
        b.MouseLeave += (_, _) => b.Background = Field;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; run(); };
        return b;
    }

    bool IsSelected(Border b) => _search.Text.Trim().Length > 0 && _rows.Count > 0 && _rows[Math.Min(_sel, _rows.Count - 1)].Row == b;

    void Mark()
    {
        if (_search.Text.Trim().Length == 0) return;
        for (int i = 0; i < _rows.Count; i++) _rows[i].Row.Background = i == _sel ? _accent : Brushes.Transparent;
        if (_rows.Count > 0) _rows[_sel].Row.BringIntoView();
    }

    void OnKey(object s, KeyEventArgs e)
    {
        if (_search.Text.Trim().Length == 0 || _rows.Count == 0) return;
        if (e.Key == Key.Down) { _sel = Math.Min(_sel + 1, _rows.Count - 1); Mark(); e.Handled = true; }
        else if (e.Key == Key.Up) { _sel = Math.Max(_sel - 1, 0); Mark(); e.Handled = true; }
        else if (e.Key == Key.Return) { Launch(_rows[_sel].App, Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; }
    }

    // ===== Menus =====

    public static string LastMenu = "";

    void AppMenu(StartApp a)
    {
        var m = new PccMenu().Header(a.Name, ShellWindows.Icon(a.Path, 40));
        m.Add("Open", "\uE8A7", () => Launch(a), bold: true);
        if (File.Exists(a.Path) || a.Path.Contains('\\')) m.Add("Run as administrator", "\uE7EF", () => Launch(a, admin: true));
        m.Line();
        if (IsPinned(a))
        {
            if (_pins.FindIndex(p => Same(p, a.Path)) > 0) m.Add("Move to front", "\uE74A", () => { _pins.RemoveAll(p => Same(p, a.Path)); _pins.Insert(0, a.Path); SavePins(); Render(); });
            m.Add("Unpin from Start", "\uE77A", () => { _pins.RemoveAll(p => Same(p, a.Path)); SavePins(); Render(); });
        }
        else m.Add("Pin to Start", "\uE718", () => { _pins.Add(a.Path); SavePins(); Render(); });
        if (OnTaskbar?.Invoke(a.Path) != true) m.Add("Pin to the taskbar", "\uE7C4", () => PinToTaskbar?.Invoke(a));
        m.Show(_panel);
        LastMenu = m.Describe();
    }

    void PowerMenu()
    {
        void Do(string text, Action run) { HideNow(); _log.Info("taskbar", "Start: " + text); run(); }
        var m = new PccMenu().Header("Leaving already?");
        m.Add("Lock", "\uE72E", () => Do("Lock", () => LockWorkStation()));
        m.Add("Sign out", "\uE748", () => Do("Sign out", () => ExitWindowsEx(0, 0)));
        m.Line();
        m.Add("Sleep", "\uE708", () => Do("Sleep", () => SetSuspendState(false, false, false)));
        m.Add("Restart", "\uE777", () => Do("Restart", () => Run("shutdown", "/r /t 0")), danger: true);
        m.Add("Shut down", "\uE7E8", () => Do("Shut down", () => Run("shutdown", "/s /hybrid /t 0")), danger: true);
        m.Show(_panel);
        LastMenu = m.Describe();
    }

    /// <summary>Test command: open the power menu, or an app's menu (at wherever the pointer is).</summary>
    public string FakeMenu(string what)
    {
        if (!IsVisible) return "Start is closed";
        if (what == "power") PowerMenu();
        else { var a = _apps.FirstOrDefault(x => x.Name.Contains(what, StringComparison.OrdinalIgnoreCase)); if (a == null) return "no app " + what; AppMenu(a); }
        return LastMenu;
    }

    static void Run(string exe, string args) { try { Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false }); } catch { } }

    static string UserName()
    {
        try
        {
            uint n = 256;
            var sb = new System.Text.StringBuilder(256);
            if (GetUserNameEx(3 /* NameDisplay */, sb, ref n) && sb.Length > 0) return sb.ToString();
        }
        catch { }
        return Environment.UserName;
    }

    // ===== Test commands =====

    public string Describe() => !IsVisible ? $"closed apps={_apps.Count} pins={_pins.Count}"
        : $"open view={(_search.Text.Length > 0 ? "search:" + _search.Text : _view)} rows={_rows.Count} first={(_rows.Count > 0 ? _rows[0].App.Name : "-")} apps={_apps.Count} pins={_pins.Count}";
    public void FakeSearch(string q) { if (IsVisible) _search.Text = q; }
    public void FakeView(string v) { if (IsVisible) { _search.Text = ""; _view = v; Render(); } }

    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("user32.dll")] static extern bool ExitWindowsEx(uint flags, uint reason);
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool wakeEventsOff);
    [DllImport("secur32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserNameEx(int format, System.Text.StringBuilder name, ref uint size);
}
