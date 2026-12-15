// The island's Notifications tab: Windows notifications mirrored into one list (the last 24),
// each new one also pops up on the island. Read from Windows' own notification store
// (%LOCALAPPDATA%\Microsoft\Windows\Notifications\wpndatabase.db, opened read-only with the SQLite
// that comes with Windows), because only Store apps may use Windows' notification listener.
// Kept in memory only: nothing is saved and nothing leaves this PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed class IslandNotifications : IIslandTab
{
    public sealed record Note(long Order, string App, string AppId, string Title, string Body, DateTime At);

    const int Max = 24;
    readonly Log _log;
    internal readonly List<Note> _notes = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly string _db = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Notifications\wpndatabase.db");
    long _last = -1;
    int _version;
    bool _warned;

    public string[] Tabs => ["notifications"];
    public event Action? Changed;
    /// <summary>A new notification arrived.</summary>
    public event Action<Note>? Arrived;
    public int Unseen { get; private set; }

    public IslandNotifications(Log log)
    {
        _log = log;
        _timer.Tick += (_, _) => Poll();
    }

    public void SetOn(bool on)
    {
        if (on == _timer.IsEnabled) return;
        if (on) { Poll(); _timer.Start(); }
        else { _timer.Stop(); _notes.Clear(); _last = -1; Unseen = 0; Bump(); }
    }

    /// <summary>Test command "island notes N": made-up notifications, to try scrolling a long list.</summary>
    public void AddTest(int n)
    {
        string[] who = ["Andy", "Daddy Dom", "Champ", "TheLegendaryOne", "Godfather"];
        for (int i = 0; i < n; i++)
            _notes.Insert(0, new Note(DateTime.Now.Ticks + i, "PCC test", "pcc.test", who[i % who.Length], $"Test notification {i + 1}", DateTime.Now.AddMinutes(-i)));
        if (_notes.Count > Max) _notes.RemoveRange(Max, _notes.Count - Max);
        _version++;
        Changed?.Invoke();
        if (n > 0) Arrived?.Invoke(_notes[0]);
    }

    public void MarkSeen() { if (Unseen == 0) return; Unseen = 0; Bump(); }

    internal void Bump() { _version++; Changed?.Invoke(); }

    void Poll()
    {
        if (!File.Exists(_db)) return;
        try
        {
            var rows = Sqlite.Query(_db,
                "SELECT n.[Order], n.Payload, n.ArrivalTime, h.PrimaryId FROM Notification n JOIN NotificationHandler h ON n.HandlerId = h.RecordId " +
                $"WHERE n.Type = 'toast' AND n.[Order] > {Math.Max(_last, 0)} ORDER BY n.[Order]");
            bool first = _last < 0;
            bool any = false;
            foreach (var r in rows)
            {
                long order = (long)r[0]!;
                _last = Math.Max(_last, order);
                var (title, body) = Texts(r[1] as byte[]);
                if (title == "" && body == "") continue;
                string appId = r[3] as string ?? "";
                var at = r[2] is long ft && ft > 0 ? DateTime.FromFileTimeUtc(ft).ToLocalTime() : DateTime.Now;
                string app = AppName(appId);
                // Tray-icon balloons have no app name of their own: their first line is the app.
                if (appId.Contains("NotifyIconGeneratedAumid", StringComparison.OrdinalIgnoreCase)) { app = title; title = body; body = ""; }
                var n = new Note(order, app, appId, title, body, at);
                _notes.Insert(0, n);
                any = true;
                // Ones already in Action Center when PCC starts are listed, not popped up.
                if (!first) { Unseen++; Arrived?.Invoke(n); }
            }
            if (first && _last < 0) _last = 0;
            while (_notes.Count > Max) _notes.RemoveAt(_notes.Count - 1);
            if (any) Bump();
        }
        catch (Exception ex)
        {
            if (!_warned) _log.Warn("notifications", "couldn't read Windows' notifications: " + ex.Message);
            _warned = true;
        }
    }

    /// <summary>The title and body from a toast's XML.</summary>
    static (string, string) Texts(byte[]? payload)
    {
        if (payload == null || payload.Length == 0) return ("", "");
        try
        {
            var x = XDocument.Parse(Encoding.UTF8.GetString(payload).TrimEnd('\0'));
            var texts = x.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value.Trim()).Where(t => t != "").ToList();
            if (texts.Count == 0) return ("", "");
            return (texts[0], string.Join(" · ", texts.Skip(1)));
        }
        catch { return ("", ""); }
    }

    // ===== App names and icons, from the Start menu's apps list =====

    static readonly Dictionary<string, string> Names = new();
    static readonly Dictionary<string, ImageSource?> Icons = new();

    static string AppName(string appId)
    {
        if (Names.TryGetValue(appId, out var n)) return n;
        n = "";
        try
        {
            var iid = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + appId, IntPtr.Zero, ref iid, out var item) == 0)
            {
                item.GetDisplayName(0 /* SIGDN_NORMALDISPLAY */, out var p);
                n = Marshal.PtrToStringUni(p) ?? "";
                Marshal.FreeCoTaskMem(p);
            }
        }
        catch { }
        if (n == "") n = appId.Split('!')[0].Split('_')[0].Split('.').Last();
        return Names[appId] = n;
    }

    internal static ImageSource? AppIcon(string appId)
    {
        if (Icons.TryGetValue(appId, out var img)) return img;
        img = null;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemAny(@"shell:AppsFolder\" + appId, IntPtr.Zero, ref iid, out object f) == 0)
            {
                ((IShellItemImageFactory)f).GetImage(new SIZE { cx = 32, cy = 32 }, 0, out var hbmp);
                if (hbmp != IntPtr.Zero)
                {
                    var bs = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bs.Freeze();
                    DeleteObject(hbmp);
                    img = bs;
                }
            }
        }
        catch { }
        return Icons[appId] = img;
    }

    // ===== The page =====

    public string Key(string tab) => $"notes{_version}|{DateTime.Now:HHmm}";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        MarkSeen();
        if (_notes.Count == 0)
        {
            w.Empty("Bell", "All quiet", "New notifications show up here. They never leave this PC.");
            return;
        }
        var head = new Grid { Margin = new Thickness(4, 0, 0, 6) };
        head.Children.Add(new TextBlock { Text = _notes.Count == 1 ? "1 notification" : $"{_notes.Count} notifications", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)w.FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center });
        var clear = new Button { Content = "Clear", Style = (Style)w.FindResource("Chip"), HorizontalAlignment = HorizontalAlignment.Right };
        clear.Click += (_, e) => { e.Handled = true; _notes.Clear(); Bump(); };
        head.Children.Add(clear);
        body.Add(head);
        foreach (var n in _notes) body.Add(Card(w, n));
    }

    UIElement Card(IslandWindow w, Note n)
    {
        var card = new Border { CornerRadius = new CornerRadius(14), Background = new SolidColorBrush(Tones.Tile), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand, ToolTip = "Open " + n.App };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = AppIcon(n.AppId);
        g.Children.Add(icon != null ? new Image { Source = icon, Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) }
                                    : new Icon { Kind = "Bell", Size = 16, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 3, 0, 0) });
        var s = new StackPanel();
        var top = new Grid();
        top.Children.Add(new TextBlock { Text = n.App, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)w.FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 40, 0) });
        top.Children.Add(new TextBlock { Text = Ago(n.At), FontSize = 11, Foreground = (Brush)w.FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Right });
        s.Children.Add(top);
        s.Children.Add(new TextBlock { Text = n.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
        if (n.Body != "") s.Children.Add(new TextBlock { Text = n.Body, FontSize = 12, Foreground = (Brush)w.FindResource("Dim"), TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 34 });
        Grid.SetColumn(s, 1);
        g.Children.Add(s);
        card.Child = g;
        card.MouseEnter += (_, _) => card.Background = new SolidColorBrush(Tones.TileHover);
        card.MouseLeave += (_, _) => card.Background = new SolidColorBrush(Tones.Tile);
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenApp(n.AppId); };
        return card;
    }

    void OpenApp(string appId)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + appId) { UseShellExecute = true }); }
        catch (Exception ex) { _log.Warn("notifications", "couldn't open the app: " + ex.Message); }
    }

    static string Ago(DateTime at)
    {
        var d = DateTime.Now - at;
        return d.TotalMinutes < 1 ? "now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes}m" : d.TotalDays < 1 ? $"{(int)d.TotalHours}h" : $"{(int)d.TotalDays}d";
    }

    // ===== Shell =====

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(int sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory { void GetImage(SIZE size, int flags, out IntPtr phbm); }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true, EntryPoint = "SHCreateItemFromParsingName")]
    static extern int SHCreateItemAny(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
}

/// <summary>Just enough of Windows' built-in SQLite (winsqlite3.dll) to read a database, read-only.</summary>
static class Sqlite
{
    const int SQLITE_ROW = 100, SQLITE_INTEGER = 1, SQLITE_FLOAT = 2, SQLITE_TEXT = 3, SQLITE_BLOB = 4;

    public static List<object?[]> Query(string file, string sql)
    {
        var rows = new List<object?[]>();
        var uri = "file:" + Uri.EscapeDataString(file.Replace('\\', '/')).Replace("%2F", "/").Replace("%3A", ":") + "?mode=ro";
        if (sqlite3_open_v2(Utf8(uri), out var db, 0x01 /* READONLY */ | 0x40 /* URI */, IntPtr.Zero) != 0) { sqlite3_close(db); throw new IOException("couldn't open the store"); }
        try
        {
            sqlite3_busy_timeout(db, 500);
            if (sqlite3_prepare_v2(db, Utf8(sql), -1, out var st, IntPtr.Zero) != 0) throw new IOException("the store has another shape");
            try
            {
                while (sqlite3_step(st) == SQLITE_ROW)
                {
                    int n = sqlite3_column_count(st);
                    var row = new object?[n];
                    for (int i = 0; i < n; i++)
                    {
                        row[i] = sqlite3_column_type(st, i) switch
                        {
                            SQLITE_INTEGER => sqlite3_column_int64(st, i),
                            SQLITE_FLOAT => sqlite3_column_double(st, i),
                            SQLITE_TEXT => Marshal.PtrToStringUTF8(sqlite3_column_text(st, i)),
                            SQLITE_BLOB => Blob(st, i),
                            _ => null,
                        };
                    }
                    rows.Add(row);
                }
            }
            finally { sqlite3_finalize(st); }
        }
        finally { sqlite3_close(db); }
        return rows;
    }

    static byte[] Blob(IntPtr st, int i)
    {
        int len = sqlite3_column_bytes(st, i);
        var b = new byte[len];
        if (len > 0) Marshal.Copy(sqlite3_column_blob(st, i), b, 0, len);
        return b;
    }

    static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    const string Dll = "winsqlite3.dll";
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_busy_timeout(IntPtr db, int ms);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr st, IntPtr tail);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_step(IntPtr st);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_finalize(IntPtr st);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_column_count(IntPtr st);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_column_type(IntPtr st, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern long sqlite3_column_int64(IntPtr st, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern double sqlite3_column_double(IntPtr st, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern IntPtr sqlite3_column_text(IntPtr st, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern IntPtr sqlite3_column_blob(IntPtr st, int i);
    [DllImport(Dll, CallingConvention = CallingConvention.StdCall)] static extern int sqlite3_column_bytes(IntPtr st, int i);
}
