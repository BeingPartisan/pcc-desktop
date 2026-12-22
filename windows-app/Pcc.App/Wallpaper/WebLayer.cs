// A see-through, screen-sized window showing one of PCC's pages (renderer/desktop or
// renderer/visualizer) in WebView2. A plain Win32 window rather than a WPF one: WPF can't
// let a web view be see-through, and this window must never take focus or clicks and never
// show in Alt+Tab or the taskbar. It shares the dashboard's browser profile (one browser
// process for all of PCC) and its https://app.pcc/ address, so the pages load the same way.
// C# talks to the page with { ch, data } messages; the page's small bridge script (Scripts.cs)
// hands them to the callbacks it registered, like Electron's preloads did.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Pcc.App.Dashboard;
using Pcc.Core;

namespace Pcc.App.Wallpaper;

sealed class WebLayer : IDisposable
{
    // --- Win32 ---
    delegate IntPtr WndProcFn(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX { public int cbSize; public uint style; public WndProcFn lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassExW(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(int ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? name);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    const string ClassName = "PccWallpaperLayer";
    const uint WS_POPUP = 0x80000000;
    const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000,
              WS_EX_NOREDIRECTIONBITMAP = 0x00200000, WS_EX_NOACTIVATE = 0x08000000;
    const uint WM_MOUSEACTIVATE = 0x21, WM_NCHITTEST = 0x84, WM_ERASEBKGND = 0x14;
    const uint SWP_NOACTIVATE = 0x10, SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4;
    static readonly IntPtr TopMost = new(-1);

    static readonly WndProcFn Proc = WndProc;   // kept alive for as long as the class is registered
    static bool _registered;

    // Never activated, never hit: clicks go to whatever is underneath. Except a window being edited
    // (Desktop mode's layout editor), which takes clicks, keys and the focus like any window.
    static readonly HashSet<IntPtr> Editable = new();
    static IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l) => Editable.Contains(h) && msg is WM_MOUSEACTIVATE or WM_NCHITTEST
        ? DefWindowProcW(h, msg, w, l)
        : msg switch
    {
        WM_MOUSEACTIVATE => new IntPtr(3),    // MA_NOACTIVATE
        WM_NCHITTEST => new IntPtr(-1),       // HTTRANSPARENT
        WM_ERASEBKGND => new IntPtr(1),
        _ => DefWindowProcW(h, msg, w, l),
    };

    // --- One browser for all of PCC ---
    static readonly Dictionary<string, Task<CoreWebView2Environment>> Envs = new();
    public static Task<CoreWebView2Environment> Environment(AppPaths paths)
    {
        // The same folder and options as the dashboard (DashboardWindow.Load), or WebView2 refuses.
        if (!Envs.TryGetValue(paths.WebProfile, out var t))
            Envs[paths.WebProfile] = t = CoreWebView2Environment.CreateAsync(null, paths.WebProfile,
                new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
        return t;
    }

    readonly Log _log;
    readonly string _name;
    CoreWebView2Controller? _ctl;
    CoreWebView2Environment? _env;
    bool _disposed;

    public IntPtr Hwnd { get; private set; }
    public CoreWebView2? Web => _ctl?.CoreWebView2;
    public bool Alive => !_disposed && Hwnd != IntPtr.Zero;
    public bool Loaded { get; private set; }
    public bool ClickThrough { get; private set; }
    /// <summary>The page has loaded (raised once, on the UI thread).</summary>
    public event Action? PageLoaded;
    /// <summary>The page loaded again (reloaded or recovered) after its first load: it starts empty.</summary>
    public event Action? PageReloaded;
    /// <summary>A message from the page's script (window.chrome.webview.postMessage).</summary>
    public event Action<JsonElement>? Message;

    WebLayer(Log log, string name) { _log = log; _name = name; }

    /// <summary>Makes the window (hidden) at these real-pixel bounds and starts loading the page. UI thread only.</summary>
    public static async Task<WebLayer> Create(AppPaths paths, Log log, string name, string page, IEnumerable<string> scripts,
        (int x, int y, int w, int h) bounds, bool overlay, bool dev)
    {
        var layer = new WebLayer(log, name);
        layer.MakeWindow(bounds, overlay);
        try
        {
            var env = await Environment(paths);
            if (layer._disposed) return layer;
            layer._env = env;
            var ctl = await env.CreateCoreWebView2ControllerAsync(layer.Hwnd);
            if (layer._disposed) { ctl.Close(); return layer; }
            layer._ctl = ctl;
            ctl.DefaultBackgroundColor = System.Drawing.Color.Transparent;
            ctl.Bounds = new System.Drawing.Rectangle(0, 0, bounds.w, bounds.h);
            ctl.IsVisible = true;
            var cw = ctl.CoreWebView2;
            cw.SetVirtualHostNameToFolderMapping(DashboardWindow.Host, Path.Combine(AppContext.BaseDirectory, "web"), CoreWebView2HostResourceAccessKind.Allow);
            cw.Settings.AreDevToolsEnabled = dev;
            cw.Settings.AreDefaultContextMenusEnabled = false;
            cw.Settings.IsStatusBarEnabled = false;
            cw.Settings.IsZoomControlEnabled = false;
            cw.Settings.AreBrowserAcceleratorKeysEnabled = false;
            cw.Settings.IsGeneralAutofillEnabled = false;
            cw.Settings.IsPasswordAutosaveEnabled = false;
            foreach (var s in scripts) await cw.AddScriptToExecuteOnDocumentCreatedAsync(s);
            cw.NewWindowRequested += (_, e) => e.Handled = true;
            cw.NavigationStarting += (_, e) =>
            {
                // Only PCC's own pages ever load here.
                if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) || u.Host != DashboardWindow.Host) e.Cancel = true;
            };
            cw.WebMessageReceived += (_, e) =>
            {
                try { using var d = JsonDocument.Parse(e.WebMessageAsJson); layer.Message?.Invoke(d.RootElement.Clone()); }
                catch (Exception ex) { log.Warn(name, "bad message from the page: " + ex.Message); }
            };
            cw.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess) { log.Warn(name, "page failed to load: " + e.WebErrorStatus); return; }
                if (layer.Loaded) { layer.PageReloaded?.Invoke(); return; }
                layer.Loaded = true;
                layer.PageLoaded?.Invoke();
            };
            cw.ProcessFailed += (_, e) => log.Warn(name, "the page's process stopped: " + e.ProcessFailedKind);
            await layer.WatchPageErrors(cw);
            cw.Navigate($"https://{DashboardWindow.Host}/renderer/{page}");
        }
        catch (Exception ex)
        {
            log.Error(name, "WebView2 failed: " + ex.Message);
            layer.Dispose();
        }
        return layer;
    }

    void MakeWindow((int x, int y, int w, int h) b, bool overlay)
    {
        var inst = GetModuleHandleW(null);
        if (!_registered)
        {
            var wc = new WNDCLASSEX { cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Proc, hInstance = inst, lpszClassName = ClassName };
            RegisterClassExW(ref wc);   // fails harmlessly if it's already registered
            _registered = true;
        }
        int ex = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP;
        if (overlay) ex |= WS_EX_TOPMOST;
        Hwnd = CreateWindowExW(ex, ClassName, "PCC " + _name, WS_POPUP, b.x, b.y, b.w, b.h, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero);
        if (Hwnd == IntPtr.Zero) throw new InvalidOperationException("could not make a window (" + Marshal.GetLastWin32Error() + ")");
        if (overlay) SetClickThrough(true);
    }

    /// <summary>For a window floating over others: clicks go straight through it to what's below.</summary>
    public void SetClickThrough(bool on)
    {
        if (!Alive || ClickThrough == on) return;
        ClickThrough = on;
        int ex = GetWindowLongW(Hwnd, -20);
        ex = on ? ex | WS_EX_LAYERED | WS_EX_TRANSPARENT : ex & ~(WS_EX_LAYERED | WS_EX_TRANSPARENT);
        SetWindowLongW(Hwnd, -20, ex);
        if (on) SetLayeredWindowAttributes(Hwnd, 0, 255, 2);   // LWA_ALPHA, fully opaque: the page decides what's see-through
    }

    /// <summary>On: the window takes clicks and keys and can have the focus (while editing). Off: back to never.</summary>
    public void SetEditable(bool on)
    {
        if (!Alive) return;
        if (on) Editable.Add(Hwnd); else Editable.Remove(Hwnd);
        int ex = GetWindowLongW(Hwnd, -20);
        SetWindowLongW(Hwnd, -20, on ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE);
        if (!on) return;
        SetForegroundWindow(Hwnd);
        try { _ctl?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
    }

    /// <summary>Over every window (true) or with the others (false); for a dialog that has to show above it.</summary>
    public void SetTopMost(bool on)
    {
        if (Alive) SetWindowPos(Hwnd, on ? TopMost : new IntPtr(-2), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Answers requests for https://{host}/... from the page with files PCC picks (pictures from a
    /// folder you chose, say). resolve gets the path after the host and returns a file, or null for "not found".</summary>
    public void ServeFiles(string host, Func<string, string?> resolve)
    {
        if (Web is not { } cw || _env is not { } env) return;
        cw.AddWebResourceRequestedFilter($"https://{host}/*", CoreWebView2WebResourceContext.All);
        cw.WebResourceRequested += (_, e) =>
        {
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var u) || u.Host != host) return;
            string? file = null;
            try { file = resolve(Uri.UnescapeDataString(u.AbsolutePath.TrimStart('/'))); } catch { }
            if (file == null || !File.Exists(file)) { e.Response = env.CreateWebResourceResponse(null, 404, "Not found", ""); return; }
            string mime = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".png" => "image/png", ".gif" => "image/gif", ".webp" => "image/webp", ".bmp" => "image/bmp", _ => "image/jpeg",
            };
            try { e.Response = env.CreateWebResourceResponse(File.OpenRead(file), 200, "OK", "Content-Type: " + mime + "\r\nCache-Control: max-age=3600"); }
            catch { e.Response = env.CreateWebResourceResponse(null, 404, "Not found", ""); }
        };
    }

    public bool Embedded => Alive && GetParent(Hwnd) != IntPtr.Zero;
    public bool Visible => Alive && IsWindowVisible(Hwnd);

    public void Show() { if (Alive) ShowWindow(Hwnd, 4); }   // SW_SHOWNOACTIVATE
    public void Hide() { if (Alive) ShowWindow(Hwnd, 0); }

    /// <summary>Over every window, but under PCC's own other always-on-top windows (the island).</summary>
    public void BringToTop()
    {
        if (!Alive) return;
        SetWindowPos(Hwnd, TopMost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        IntPtr lowest = IntPtr.Zero;
        uint me = (uint)System.Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (h == Hwnd) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (pid == me && IsWindowVisible(h) && (GetWindowLongW(h, -20) & WS_EX_TOPMOST) != 0) lowest = h;
            return true;
        }, IntPtr.Zero);
        if (lowest != IntPtr.Zero) SetWindowPos(Hwnd, lowest, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>New real-pixel bounds (screen bounds while floating; Embed handles the wallpaper case).</summary>
    public void SetBounds(int x, int y, int w, int h)
    {
        if (!Alive) return;
        SetWindowPos(Hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        if (_ctl != null) _ctl.Bounds = new System.Drawing.Rectangle(0, 0, w, h);
    }

    /// <summary>The window moved or changed parent: the web view must hear about it.</summary>
    public void Moved() { try { _ctl?.NotifyParentWindowPositionChanged(); } catch { } }

    /// <summary>Less memory while nothing is drawn (the browser may trim this page).</summary>
    public void SetQuiet(bool quiet)
    {
        try { if (Web != null) Web.MemoryUsageTargetLevel = quiet ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; }
        catch { }
    }

    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    /// <summary>A message for the page's bridge: its callbacks for this channel get data.</summary>
    public void Post(string ch, object? data)
    {
        if (!Loaded || Web == null) return;
        try { Web.PostWebMessageAsJson(JsonSerializer.Serialize(new { ch, data }, Json)); }
        catch (Exception ex) { _log.Warn(_name, "could not reach the page: " + ex.Message); }
    }

    // Errors in the page go to PCC's log (they'd otherwise vanish).
    async Task WatchPageErrors(CoreWebView2 cw)
    {
        await cw.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
        cw.GetDevToolsProtocolEventReceiver("Runtime.exceptionThrown").DevToolsProtocolEventReceived += (_, e) =>
        {
            try
            {
                using var d = JsonDocument.Parse(e.ParameterObjectAsJson);
                var ex = d.RootElement.GetProperty("exceptionDetails");
                string text = ex.TryGetProperty("exception", out var o) && o.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : ex.GetProperty("text").GetString() ?? "";
                _log.Error(_name, "page: " + text.Split('\n')[0]);
            }
            catch { }
        };
        cw.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled").DevToolsProtocolEventReceived += (_, e) =>
        {
            try
            {
                using var d = JsonDocument.Parse(e.ParameterObjectAsJson);
                string type = d.RootElement.GetProperty("type").GetString() ?? "";
                if (type is not ("error" or "warning")) return;
                var parts = d.RootElement.GetProperty("args").EnumerateArray()
                    .Select(a => a.TryGetProperty("value", out var v) ? v.ToString() : a.TryGetProperty("description", out var ds) ? ds.GetString() ?? "" : "");
                _log.Write(type == "error" ? "error" : "warn", _name, "page: " + string.Join(" ", parts).Split('\n')[0]);
            }
            catch { }
        };
    }

    /// <summary>Runs a script in the page and returns its answer as JSON (for tests).</summary>
    public async Task<string> Eval(string js)
    {
        if (Web == null) return "not ready";
        var req = JsonSerializer.Serialize(new { expression = js, awaitPromise = true, returnByValue = true });
        var res = await Web.CallDevToolsProtocolMethodAsync("Runtime.evaluate", req);
        using var d = JsonDocument.Parse(res);
        var root = d.RootElement;
        if (root.TryGetProperty("exceptionDetails", out var ex)) return "ERROR " + ex.GetRawText();
        return root.GetProperty("result").TryGetProperty("value", out var v) ? v.GetRawText() : root.GetProperty("result").GetRawText();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _ctl?.Close(); } catch { }
        _ctl = null;
        if (Hwnd != IntPtr.Zero) DestroyWindow(Hwnd);
        Hwnd = IntPtr.Zero;
    }
}
