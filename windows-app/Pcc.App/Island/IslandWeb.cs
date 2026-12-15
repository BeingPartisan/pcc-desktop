// The island's Web tab: your sites as tiles. A click opens the site in a small browser that hangs
// under the island (the "web drawer"). Each opened site stays alive when the drawer is hidden, so
// YouTube Music keeps playing; a dot on its tile shows it's open, and × in the drawer closes it.
// Sign-ins are kept in PCC's own browser profile (web-drawer folder), separate from the dashboard.
// Add a site by copying its address and pressing Add; site icons are saved after the first visit.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed class IslandWeb : IIslandTab
{
    public sealed record Site(string Name, string Url);

    const int Max = 16;
    readonly string _file, _profile, _icons;
    readonly Log _log;
    internal readonly List<Site> _sites = new();
    internal readonly Dictionary<string, WebView2> _open = new();   // url → its live page
    internal WebDrawer? _drawer;
    internal int _version;

    public string[] Tabs => ["web"];
    public event Action? Changed;

    public IslandWeb(string file, string profileFolder, string iconFolder, Log log)
    {
        _file = file; _profile = profileFolder; _icons = iconFolder; _log = log;
        try
        {
            if (File.Exists(file)) _sites.AddRange(JsonSerializer.Deserialize<List<Site>>(File.ReadAllText(file)) ?? []);
            else _sites.AddRange(
            [
                new("YouTube Music", "https://music.youtube.com/"),
                new("YouTube", "https://www.youtube.com/"),
                new("WhatsApp", "https://web.whatsapp.com/"),
                new("Gmail", "https://mail.google.com/"),
                new("Claude", "https://claude.ai/"),
                new("Calendar", "https://calendar.google.com/"),
            ]);
        }
        catch (Exception ex) { _log.Warn("web", "couldn't read web sites: " + ex.Message); }
    }

    internal void Save()
    {
        try { File.WriteAllText(_file, JsonSerializer.Serialize(_sites)); } catch (Exception ex) { _log.Warn("web", "couldn't save web sites: " + ex.Message); }
        Bump();
    }

    void Bump() { _version++; Changed?.Invoke(); }

    public string Key(string tab) => $"web{_version}|{string.Join(",", _open.Keys)}";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var s in _sites) grid.Children.Add(SiteTile(w, s));
        if (_sites.Count < Max) grid.Children.Add(AddTile(w));
        body.Add(grid);
    }

    UIElement SiteTile(IslandWindow w, Site s)
    {
        bool live = _open.ContainsKey(s.Url);
        var tile = new Border { Width = 58, Height = 70, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand, ToolTip = s.Url };
        var g = new Grid();
        var st = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        var face = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Tones.Tile), HorizontalAlignment = HorizontalAlignment.Center };
        var img = IconFor(s.Url);
        face.Child = img != null ? new Image { Source = img, Width = 22, Height = 22 }
            : new TextBlock { Text = s.Name.Length > 0 ? s.Name[..1].ToUpperInvariant() : "?", FontSize = 17, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        st.Children.Add(face);
        st.Children.Add(new TextBlock { Text = s.Name, FontSize = 10.5, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 56, Margin = new Thickness(0, 5, 0, 0) });
        g.Children.Add(st);
        if (live) g.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(36, 0, 0, 0) });
        var x = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Tones.Chip), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, 2, 0),
            Child = new Icon { Kind = "X", Size = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Visibility = Visibility.Collapsed, ToolTip = "Remove" };
        x.MouseLeftButtonUp += (_, e) => { e.Handled = true; Close(s.Url); _sites.Remove(s); Save(); };
        g.Children.Add(x);
        tile.Child = g;
        tile.MouseEnter += (_, _) => { face.Background = new SolidColorBrush(Tones.TileHover); x.Visibility = Visibility.Visible; };
        tile.MouseLeave += (_, _) => { face.Background = new SolidColorBrush(Tones.Tile); x.Visibility = Visibility.Collapsed; };
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; _ = Show(w, s); };
        return tile;
    }

    UIElement AddTile(IslandWindow w)
    {
        var tile = new Border { Width = 58, Height = 70, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand, ToolTip = "Copy a web address, then press Add" };
        var st = new StackPanel();
        var face = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.2), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new Icon { Kind = "Plus", Size = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        st.Children.Add(face);
        st.Children.Add(new TextBlock { Text = "Add", FontSize = 10.5, FontWeight = FontWeights.Medium, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0), Foreground = (Brush)w.FindResource("Dim") });
        tile.Child = st;
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; AddFromClipboard(); };
        return tile;
    }

    internal void AddFromClipboard()
    {
        string text = "";
        try { if (Clipboard.ContainsText()) text = Clipboard.GetText().Trim(); } catch { }
        if (!text.StartsWith("http", StringComparison.OrdinalIgnoreCase) && text.StartsWith("www.")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) { _log.Info("web", "Add: no web address copied"); return; }
        if (_sites.Any(s => s.Url == uri.ToString())) return;
        string host = uri.Host.StartsWith("www.") ? uri.Host[4..] : uri.Host;
        string name = host.Split('.')[0];
        _sites.Add(new Site(char.ToUpper(name[0]) + name[1..], uri.ToString()));
        Save();
    }

    // ===== The drawer =====

    /// <summary>Opens a site by name (test command).</summary>
    public void OpenByName(IslandWindow w, string name) { var s = _sites.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (s != null) _ = Show(w, s); }

    internal async Task Show(Window? w, Site s)
    {
        try
        {
            if (_drawer == null || !_drawer.IsLoaded) { _drawer = new WebDrawer(); _drawer.CloseSite += () => { if (_drawer?.Current is string u) Close(u); }; }
            if (!_open.TryGetValue(s.Url, out var web))
            {
                web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 18, 18, 20) };
                _open[s.Url] = web;
                _drawer.Put(web, s.Name, s.Url);
                _drawer.ShowUnder(w);
                var env = await CoreWebView2Environment.CreateAsync(null, _profile);
                await web.EnsureCoreWebView2Async(env);
                web.CoreWebView2.Settings.IsStatusBarEnabled = false;
                // Links that open a new window open in the same drawer.
                web.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; web.CoreWebView2.Navigate(e.Uri); };
                web.CoreWebView2.FaviconChanged += async (_, _) => await SaveIcon(web, s.Url);
                web.CoreWebView2.Navigate(s.Url);
                Bump();
            }
            else
            {
                _drawer.Put(web, s.Name, s.Url);
                _drawer.ShowUnder(w);
            }
        }
        catch (Exception ex) { _log.Warn("web", $"couldn't open {s.Name}: {ex.Message}"); }
    }

    internal void Close(string url)
    {
        if (!_open.Remove(url, out var web)) return;
        if (_drawer?.Current == url) _drawer.Hide();
        _drawer?.Remove(web);
        try { web.Dispose(); } catch { }
        Bump();
    }

    // ===== Site icons, saved after the first visit =====

    readonly Dictionary<string, ImageSource?> _iconCache = new();

    string IconPath(string url) => Path.Combine(_icons, Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host + ".png" : "x.png");

    internal ImageSource? IconFor(string url)
    {
        if (_iconCache.TryGetValue(url, out var c)) return c;
        ImageSource? img = null;
        try
        {
            var p = IconPath(url);
            if (File.Exists(p))
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(p); bi.EndInit(); bi.Freeze();
                img = bi;
            }
        }
        catch { }
        if (img != null) _iconCache[url] = img;
        return img;
    }

    async Task SaveIcon(WebView2 web, string url)
    {
        try
        {
            using var stream = await web.CoreWebView2.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream == null || stream.Length < 50) return;
            Directory.CreateDirectory(_icons);
            using (var f = File.Create(IconPath(url))) await stream.CopyToAsync(f);
            _iconCache.Remove(url);
            Bump();
        }
        catch { }
    }
}

/// <summary>The small browser that hangs under the island. Hides (doesn't close) when you click away.</summary>
sealed class WebDrawer : Window
{
    readonly Grid _host = new();
    readonly TextBlock _title = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0xED, 0xE8)) };
    WebView2? _web;
    bool _moved;
    public string? Current { get; private set; }
    public event Action? CloseSite;

    public WebDrawer()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = true;   // minimised, it waits in the taskbar (and keeps playing)
        Title = "PCC Web";
        Width = 420; Height = 620;
        Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0C));
        FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Geist");
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        root.RowDefinitions.Add(new RowDefinition());
        var bar = new Grid { Margin = new Thickness(8, 0, 8, 0), Background = Brushes.Transparent };
        // Drag it by the top bar; once moved, it stays where you put it.
        bar.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 1) { try { DragMove(); _moved = true; } catch { } } };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(Btn("ChevronLeft", "Back", () => { if (_web?.CanGoBack == true) _web.GoBack(); }));
        left.Children.Add(Btn("RotateCcw", "Reload", () => _web?.Reload()));
        bar.Children.Add(left);
        _title.Margin = new Thickness(6, 0, 6, 0);
        Grid.SetColumn(_title, 1); bar.Children.Add(_title);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(Btn("ExternalLink", "Open in your browser", () =>
        {
            var u = _web?.Source?.ToString() ?? Current;
            if (u != null) try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u) { UseShellExecute = true }); } catch { }
        }));
        right.Children.Add(Btn("Minus", "Minimise (keeps playing; it waits in the taskbar)", () => WindowState = WindowState.Minimized));
        right.Children.Add(Btn("X", "Close this site", () => CloseSite?.Invoke()));
        Grid.SetColumn(right, 2); bar.Children.Add(right);
        root.Children.Add(bar);
        Grid.SetRow(_host, 1);
        root.Children.Add(_host);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            // Windows 11's rounded corners and a dark border.
            var h = new WindowInteropHelper(this).Handle;
            int round = 2, dark = 1;
            DwmSetWindowAttribute(h, 33, ref round, 4);
            DwmSetWindowAttribute(h, 20, ref dark, 4);
        };
    }

    Button Btn(string icon, string tip, Action click)
    {
        var b = new Button { Width = 30, Height = 28, ToolTip = tip, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
            Content = new Icon { Kind = icon, Size = 15, Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 0xEF, 0xED, 0xE8)) } };
        b.Template = FlatTemplate;
        b.Click += (_, _) => click();
        return b;
    }

    static readonly ControlTemplate FlatTemplate = MakeFlat();
    static ControlTemplate MakeFlat()
    {
        var t = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        t.VisualTree = bd;
        return t;
    }

    /// <summary>Shows this page in the drawer (other open pages stay alive, just not shown).</summary>
    public void Put(WebView2 web, string title, string url)
    {
        if (!_host.Children.Contains(web)) _host.Children.Add(web);
        foreach (UIElement c in _host.Children) c.Visibility = c == web ? Visibility.Visible : Visibility.Hidden;
        _web = web;
        _title.Text = title;
        Title = title + " · PCC";
        Current = url;
    }

    public void Remove(WebView2 web) { _host.Children.Remove(web); if (_web == web) { _web = null; Current = null; } }

    /// <summary>Hangs it under the island, centred on it.</summary>
    public void ShowUnder(Window? island)
    {
        if (!_moved)
        {
            // Under the old island's window, or (new island) at the top centre of the main screen.
            double cx = island != null ? island.Left + island.ActualWidth / 2 : SystemParameters.WorkArea.Left + SystemParameters.WorkArea.Width / 2;
            Left = cx - Width / 2;
            Top = (island?.Top ?? 0) + 50;
        }
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
