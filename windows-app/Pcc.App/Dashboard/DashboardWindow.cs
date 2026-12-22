// The dashboard window: PCC's own renderer/index.html in WebView2 (the Edge engine built into
// Windows), served from the app's web\ folder as https://app.pcc/ so it behaves like a website
// (storage, fonts, audio all work). window.pcc comes from BridgeScript; every call goes to the
// Bridge and the answer comes back.
// Closing the window only hides it for now (Phase 1-2), because the dashboard still does the
// thinking (sync merging, the island's feed). Once the core takes that over, closing will unload
// it completely to save memory (Unload()).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Pcc.Core;

namespace Pcc.App.Dashboard;

public sealed class DashboardWindow : Window
{
    public const string Host = "app.pcc";
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    readonly WebView2 _web = new();
    readonly AppPaths _paths;
    readonly Bridge _bridge;
    readonly Log _log;
    readonly SettingsStore _settings;
    readonly bool _dev;
    bool _quitting;

    public bool Ready { get; private set; }
    /// <summary>Dashboard data moved across from Electron PCC, waiting to go into the page (or null).</summary>
    public string? ImportFile { get; set; }
    /// <summary>Custom images, sounds and the wallpaper, served to the page (see LocalFiles).</summary>
    public LocalFiles? Files { get; set; }
    public event Action? PageLoaded;

    public DashboardWindow(AppPaths paths, Bridge bridge, Log log, SettingsStore settings, bool dev)
    {
        _paths = paths; _bridge = bridge; _log = log; _settings = settings; _dev = dev;
        Title = "PCC Calypso";
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/pcc.ico"));
        Background = new SolidColorBrush(Color.FromRgb(14, 15, 20));
        _web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(14, 15, 20);
        Content = _web;
        RestorePlace();
        _bridge.Emitted += OnEmit;
    }

    public async Task Load()
    {
        var env = await CoreWebView2Environment.CreateAsync(null, _paths.WebProfile,
            new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
        await _web.EnsureCoreWebView2Async(env);
        var cw = _web.CoreWebView2;
        var web = Path.Combine(AppContext.BaseDirectory, "web");
        cw.SetVirtualHostNameToFolderMapping(Host, web, CoreWebView2HostResourceAccessKind.Allow);
        cw.Settings.AreDevToolsEnabled = _dev;
        cw.Settings.AreDefaultContextMenusEnabled = _dev;
        cw.Settings.IsStatusBarEnabled = false;
        cw.Settings.IsZoomControlEnabled = false;
        cw.Settings.IsGeneralAutofillEnabled = false;
        cw.Settings.IsPasswordAutosaveEnabled = false;
        await cw.AddScriptToExecuteOnDocumentCreatedAsync(BridgeScript.Source);
        await cw.AddScriptToExecuteOnDocumentCreatedAsync(WindowControls.Script);
        if (ImportFile != null && File.Exists(ImportFile))
            await cw.AddScriptToExecuteOnDocumentCreatedAsync(ImportScript(File.ReadAllText(ImportFile)));
        cw.WebMessageReceived += OnMessage;
        cw.AddWebResourceRequestedFilter($"https://{LocalFiles.Host}/*", CoreWebView2WebResourceContext.All);
        cw.WebResourceRequested += (_, e) =>
        {
            var file = Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var u) ? Files?.Resolve(u) : null;
            try
            {
                e.Response = file == null
                    ? cw.Environment.CreateWebResourceResponse(null, 404, "Not found", "")
                    : cw.Environment.CreateWebResourceResponse(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), 200, "OK",
                        $"Content-Type: {LocalFiles.ContentType(file)}\r\nCache-Control: no-cache\r\nAccess-Control-Allow-Origin: https://{Host}");
            }
            catch { e.Response = cw.Environment.CreateWebResourceResponse(null, 404, "Not found", ""); }
        };

        // Links to websites open in the normal browser, never inside PCC.
        cw.NewWindowRequested += (_, e) => { e.Handled = true; OpenExternal(e.Uri); };
        cw.NavigationStarting += (_, e) =>
        {
            if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) && u.Host != Host && u.Host != LocalFiles.Host) { e.Cancel = true; OpenExternal(e.Uri); }
        };
        cw.NavigationCompleted += (_, e) =>
        {
            Ready = e.IsSuccess;
            _log.Info("dashboard", e.IsSuccess ? "loaded" : "failed to load: " + e.WebErrorStatus);
            PostWindowState();
            PageLoaded?.Invoke();
        };
        await WatchPageErrors(cw);
        cw.Navigate($"https://{Host}/renderer/index.html");
    }

    // Puts the imported data in before PCC's own scripts read it, once (the flag stops it repeating).
    static string ImportScript(string json) => $$"""
        (() => {
          if (window !== window.top || location.host !== '{{Host}}' || localStorage.getItem('__importedFromElectron')) return;
          const data = {{json}};
          // The Aesthetic widget's pictures are kept full size in Electron PCC (no storage limit there); here they'd
          // overflow the page's ~10 MB, so they go in last, shrunk to screen size, once the rest is safely in.
          const pictures = data.images; delete data.images;
          for (const [k, v] of Object.entries(data)) { try { localStorage.setItem(k, v); } catch (e) { console.error('import: could not restore ' + k, e); } }
          localStorage.setItem('__importedFromElectron', String(Date.now()));
          if (pictures) {
            let list = []; try { list = JSON.parse(pictures); } catch (e) {}
            const shrink = url => new Promise(done => {
              const img = new Image();
              img.onload = () => {
                const k = Math.min(1, 1600 / Math.max(img.width, img.height));
                if (k === 1 && url.length < 400000) return done(url);
                const c = document.createElement('canvas'); c.width = Math.round(img.width * k); c.height = Math.round(img.height * k);
                c.getContext('2d').drawImage(img, 0, 0, c.width, c.height);
                done(c.toDataURL('image/jpeg', 0.82));
              };
              img.onerror = () => done(null);
              img.src = url;
            });
            Promise.all(list.map(shrink)).then(small => {
              const keep = small.filter(Boolean);
              while (keep.length) { try { localStorage.setItem('images', JSON.stringify(keep)); break; } catch (e) { keep.pop(); } }
              console.info('import: ' + keep.length + ' of ' + list.length + ' pictures moved across');
              if (typeof state !== 'undefined') { state.images = keep; if (typeof updateAestheticWidget === 'function') updateAestheticWidget(); }
            });
          }
        })();
        """;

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
                _log.Error("page", text.Split('\n')[0]);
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
                _log.Write(type == "error" ? "error" : "warn", "page", string.Join(" ", parts).Split('\n')[0]);
            }
            catch { }
        };
    }

    async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        int id = -1;
        object? result = null;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("win", out var win)) { WindowControls.Handle(this, win.GetString() ?? ""); return; }
            id = root.GetProperty("id").GetInt32();
            string name = root.GetProperty("name").GetString() ?? "";
            var args = root.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Select(x => x.Clone()).ToArray() : Array.Empty<JsonElement>();
            result = await _bridge.Call(name, args);
        }
        catch (Exception ex) { _log.Error("bridge", "bad message: " + ex.Message); }
        if (id >= 0) Post(new { id, result });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowControls.Attach(this);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        PostWindowState();
    }

    /// <summary>Dark or light window frame, following PCC's theme.</summary>
    public void SetDark(bool dark) => WindowControls.SetDark(this, dark);

    void PostWindowState() => Post(new { winState = new { max = WindowState == WindowState.Maximized } });

    void OnEmit(string listener, object? payload)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(() => OnEmit(listener, payload))); return; }
        Post(new { @event = listener, data = payload });
    }

    void Post(object message)
    {
        try { _web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message, Json)); }
        catch (Exception ex) { _log.Error("bridge", "could not answer: " + ex.Message); }
    }

    /// <summary>The web engine's processes (for Settings > Performance).</summary>
    public int[]? WebProcessIds() =>
        _web.CoreWebView2?.Environment.GetProcessInfos().Select(p => p.ProcessId).ToArray();

    // Runs a script in the page and waits for its answer (promises included). For tests only.
    public async Task<string> Eval(string js)
    {
        if (_web.CoreWebView2 == null) return "not ready";
        var req = JsonSerializer.Serialize(new { expression = js, awaitPromise = true, returnByValue = true });
        var res = await _web.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", req);
        using var d = JsonDocument.Parse(res);
        var root = d.RootElement;
        if (root.TryGetProperty("exceptionDetails", out var ex)) return "ERROR " + ex.GetRawText();
        return root.GetProperty("result").TryGetProperty("value", out var v) ? v.GetRawText() : root.GetProperty("result").GetRawText();
    }

    public async Task Screenshot(string path)
    {
        if (_web.CoreWebView2 == null) return;
        await using var f = File.Create(path);
        await _web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, f);
    }

    public void ShowAndFocus()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false;   // come to the front even when Windows would rather flash the taskbar
        _web.Focus();
    }

    public void Toggle()
    {
        if (IsVisible && IsActive) Hide(); else ShowAndFocus();
    }

    /// <summary>Close for real (quitting PCC, or unloading to save memory).</summary>
    public void Unload()
    {
        _quitting = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        SavePlace();
        if (!_quitting) { e.Cancel = true; Hide(); return; }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _bridge.Emitted -= OnEmit;
        _web.Dispose();
    }

    void RestorePlace()
    {
        var p = _settings.Get<double[]?>("window", null);
        Width = 1280; Height = 820;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (p is { Length: 5 } && p[2] > 400 && p[3] > 300
            && p[0] > SystemParameters.VirtualScreenLeft - 50 && p[1] > SystemParameters.VirtualScreenTop - 50
            && p[0] < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100
            && p[1] < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = p[0]; Top = p[1]; Width = p[2]; Height = p[3];
        }
        // PCC opens full screen (maximised); the saved size is where it goes when un-maximised.
        WindowState = WindowState.Maximized;
    }

    void SavePlace()
    {
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (r.Width > 0) _settings.Set("window", new[] { r.Left, r.Top, r.Width, r.Height, WindowState == WindowState.Maximized ? 1.0 : 0.0 });
    }

    public static void OpenExternal(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http" && u.Scheme != "mailto")) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
