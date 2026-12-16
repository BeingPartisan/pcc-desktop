// The island's window and frame loop, built like NotchPixel's overlay: a plain Win32 pop-up that
// never takes focus (no-activate, tool window, topmost, no redirection bitmap), drawn by GpuSurface.
// It runs on its own thread, so nothing the dashboard or WPF does can make the island stutter.
// The window stays one fixed size; only the drawing inside animates. Clicks pass through everywhere
// except over the island's shape: the loop checks the pointer each frame and switches the window's
// click-through flag. The wheel comes from a low-level hook, since Windows sends it to the focused window.
using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using SkiaSharp;

namespace Pcc.App.Island2;

/// <summary>What the overlay asks of the island it shows. Called only on the island's thread.</summary>
interface IOverlayScene
{
    /// <summary>0 arrow, 1 hand, 2 text cursor.</summary>
    int CursorAt(float x, float y) => 0;
    /// <summary>Moves animations on by dt seconds; true while anything still moves (keep drawing).</summary>
    bool Step(double dt, OverlayPointer pointer);
    /// <summary>Draws the island; the canvas is in device-independent pixels (scale already applied).</summary>
    void Draw(SKCanvas canvas, float widthDip, float heightDip);
    /// <summary>Whether a point (dip, window space) is on the island and should catch the mouse.</summary>
    bool Catches(float x, float y);
    /// <summary>The island's current outline (dip, window space), for the wheel area.</summary>
    SKRect Bounds { get; }
    /// <summary>Frosted glass behind the island (dip, window space): its rounded rectangle and how much it shows (0 = none).</summary>
    (SKRect Rect, float Radius, float Alpha) Backdrop => default;
    /// <summary>Settings > Island > Blur behind it is on.</summary>
    bool BlurOn => false;
    void MouseDown(float x, float y, bool right);
    void MouseUp(float x, float y, bool right);
    void Wheel(float x, float y, int delta, bool horizontal);
    void Char(char c) { }
    void Key(int vk, bool ctrl) { }
    void FocusLost() { }
    /// <summary>Files dragged over the island (dip, window space). Enter returns whether it takes them.</summary>
    bool DragEnter(string[] files, float x, float y) => false;
    void DragOver(float x, float y) { }
    void DragLeave() { }
    void Drop(string[] files, float x, float y) { }
}

/// <summary>Where the pointer is, in the island window's dip space, and whether it's over the window at all.</summary>
readonly record struct OverlayPointer(float X, float Y, bool Inside, bool LeftDown);

sealed class IslandOverlay : IDisposable
{
    readonly Thread _thread;
    readonly ConcurrentQueue<Action> _todo = new();
    readonly ManualResetEventSlim _ready = new();
    readonly Func<IOverlayScene> _makeScene;
    IOverlayScene? _scene;
    GpuSurface? _gpu;
    IntPtr _hwnd;
    uint _threadId;
    volatile bool _quit;
    bool _clickThrough = true, _dirty = true, _visible = true;
    float _scale = 1;
    int _x, _y, _w, _h;           // physical pixels
    Pcc.App.Island.IslandWheel? _wheel;
    Exception? _startError;

    public string Adapter => _gpu?.Adapter ?? "";
    public IntPtr Hwnd => _hwnd;
    public event Action<string>? Failed;

    /// <param name="makeScene">Builds the scene on the island's thread.</param>
    public IslandOverlay(Func<IOverlayScene> makeScene, int x, int y, int w, int h)
    {
        _makeScene = makeScene;
        (_x, _y, _w, _h) = (x, y, w, h);
        _thread = new Thread(Run) { IsBackground = true, Name = "PCC island" };
        _thread.SetApartmentState(ApartmentState.STA);   // the text box pastes from the clipboard
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(10000);
        if (_startError != null) throw new InvalidOperationException("The island could not start: " + _startError.Message, _startError);
    }

    /// <summary>Runs an action on the island's thread (soon, before the next frame).</summary>
    public void Post(Action a)
    {
        _todo.Enqueue(a);
        if (_threadId != 0) PostThreadMessageW(_threadId, WM_APP, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Asks for a new frame (data changed).</summary>
    public void Invalidate() => Post(() => _dirty = true);

    public void Place(int x, int y, int w, int h) => Post(() =>
    {
        (_x, _y, _w, _h) = (x, y, w, h);
        SetWindowPos(_hwnd, HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE);
        _scale = GetDpiForWindow(_hwnd) / 96f;
        _gpu?.Resize(w, h);
        _dirty = true;
    });

    public string Describe() => $"win={_x},{_y} {_w}x{_h} scale={_scale} visible={_visible} through={_clickThrough} blur={BlurState} scene={(_scene as IslandScene)?.Describe()} drop={(_dropError == "" ? "ok" : _dropError)}";

    public void SetVisible(bool on) => Post(() =>
    {
        if (_visible == on) return;
        _visible = on;
        ShowWindow(_hwnd, on ? SW_SHOWNOACTIVATE : SW_HIDE);
        _dirty = true;
    });

    public void KeepOnTop() => Post(() => SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE));

    public float Scale => _scale;

    // ---------- the island's thread ----------

    static readonly WndProc s_proc = Proc;
    static IslandOverlay? s_creating;
    static readonly ConcurrentDictionary<IntPtr, IslandOverlay> s_all = new();

    void Run()
    {
        try
        {
            SetThreadDpiAwarenessContext(new IntPtr(-4));   // per-monitor v2
            _threadId = GetCurrentThreadId();
            var wc = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_proc),
                hInstance = GetModuleHandleW(null), lpszClassName = "PCC.Island", hCursor = LoadCursorW(IntPtr.Zero, 32512),
            };
            RegisterClassExW(ref wc);   // fails harmlessly if a second island registers it again
            s_creating = this;
            // WS_EX_TRANSPARENT only lets clicks through to other apps' windows on a layered window.
            _hwnd = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_NOREDIRECTIONBITMAP | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_LAYERED,
                "PCC.Island", "PCC island", WS_POPUP, _x, _y, _w, _h, IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
            s_creating = null;
            if (_hwnd == IntPtr.Zero) throw new InvalidOperationException("CreateWindowEx failed: " + Marshal.GetLastWin32Error());
            s_all[_hwnd] = this;
            SetLayeredWindowAttributes(_hwnd, 0, 255, 2 /* LWA_ALPHA: fully opaque, drawn by DirectComposition */);
            int no = 1; DwmSetWindowAttribute(_hwnd, 33, ref no, 4);       // square corners (no Windows 11 rounding)
            int none = unchecked((int)0xFFFFFFFE); DwmSetWindowAttribute(_hwnd, 34, ref none, 4);   // no border colour
            _scale = GetDpiForWindow(_hwnd) / 96f;
            _gpu = new GpuSurface(_hwnd, _w, _h);
            _scene = _makeScene();
            if (_scene is IslandScene isc)
            {
                isc.KeyboardWanted = SetKeyboardNow;
                // Dragging out blocks inside Windows' drag loop, so it runs between frames, not inside one.
                isc.DragOutWanted = paths => Post(() => { try { OleDrag.DragOut(paths); } catch (Exception e) { Failed?.Invoke("drag: " + e.Message); } _pressed = false; _dirty = true; });
            }
            try { if (OleDrag.Register(_hwnd, new DropSink(this)) is { Length: > 0 } why) _dropError = why; } catch (Exception e) { _dropError = e.Message; }
            _wheel = new Pcc.App.Island.IslandWheel(_hwnd);
            _wheel.Enable(true);
            ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
        }
        catch (Exception e) { _startError = e; _ready.Set(); return; }
        _ready.Set();
        Loop();
        OleDrag.Revoke(_hwnd);
        _wheel?.Dispose();
        _backdrop?.Dispose();
        try { _gpu?.Dispose(); } catch { }
        s_all.TryRemove(_hwnd, out _);
        DestroyWindow(_hwnd);
    }

    /// <summary>Turns Windows' drag calls (screen pixels) into the scene's (dip, window space).</summary>
    sealed class DropSink(IslandOverlay o) : IDropSink
    {
        (float, float) Dip(int x, int y) => ((x - o._x) / o._scale, (y - o._y) / o._scale);
        public bool DragEnter(string[] files, int x, int y) { var (a, b) = Dip(x, y); o._dirty = true; return o._scene?.DragEnter(files, a, b) == true; }
        public void DragOver(int x, int y) { var (a, b) = Dip(x, y); o._scene?.DragOver(a, b); }
        public void DragLeave() => o._scene?.DragLeave();
        public void Drop(string[] files, int x, int y) { var (a, b) = Dip(x, y); o._scene?.Drop(files, a, b); o._dirty = true; }
    }

    long _last = Stopwatch.GetTimestamp();
    bool _wasNear;

    void Loop()
    {
        while (!_quit)
        {
            while (PeekMessageW(out var m, IntPtr.Zero, 0, 0, PM_REMOVE))
            {
                if (m.message == WM_QUIT) { _quit = true; break; }
                TranslateMessage(ref m); DispatchMessageW(ref m);
            }
            while (_todo.TryDequeue(out var a)) { try { a(); } catch (Exception e) { Failed?.Invoke(e.Message); } }
            if (_quit) break;

            long now = Stopwatch.GetTimestamp();
            double dt = (now - _last) / (double)Stopwatch.Frequency;
            _last = now;
            var p = Pointer();
            bool moving;
            try { moving = _scene!.Step(dt, p); }
            catch (Exception e) { Failed?.Invoke("step: " + e.Message); moving = false; }
            UpdateClickThrough(p);
            UpdateWheelArea();

            if (_visible && (moving || _dirty))
            {
                _dirty = false;
                try { _gpu!.Render(c => { c.Scale(_scale); _scene!.Draw(c, _w / _scale, _h / _scale); }); }
                catch (Exception e) { Failed?.Invoke("draw: " + e.Message); Thread.Sleep(200); }
                UpdateBackdrop();
                if (moving) continue;   // the frame-latency wait inside Render paces us to the screen
            }
            // Idle: sleep until a message or a post arrives; poll the pointer for hover (faster when it's near).
            bool near = p.Inside || NearIsland(p);
            _wasNear = near;
            MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, near ? 16u : 50u, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        }
    }

    // ---- frosted glass (Settings > Island > Blur behind it) ----
    IslandBackdrop? _backdrop;
    bool _blurTried;
    public string BlurState { get; private set; } = "off";

    void UpdateBackdrop()
    {
        if (_scene == null) return;
        if (!_scene.BlurOn)
        {
            if (_backdrop != null)
            {
                _backdrop.Dispose(); _backdrop = null;
                int off = 0; DwmSetWindowAttribute(_hwnd, 17 /* stop using the host backdrop */, ref off, 4);
            }
            _blurTried = false; BlurState = "off";
            return;
        }
        if (_backdrop == null && !_blurTried)
        {
            _blurTried = true;
            _backdrop = IslandBackdrop.Create(_hwnd, out var why);
            BlurState = _backdrop != null ? "on" : "unavailable: " + why;
            if (_backdrop == null) Failed?.Invoke("blur: " + why);
        }
        if (_backdrop == null) return;
        var (r, radius, alpha) = _scene.Backdrop;
        _backdrop.Update(new SKRect(r.Left * _scale, r.Top * _scale, r.Right * _scale, r.Bottom * _scale), radius * _scale, alpha);
    }

    bool NearIsland(OverlayPointer p)
    {
        if (_scene == null) return false;
        var b = _scene.Bounds; b.Inflate(120, 120);
        return b.Contains(p.X, p.Y);
    }

    OverlayPointer Pointer()
    {
        GetCursorPos(out var pt);
        float x = (pt.X - _x) / _scale, y = (pt.Y - _y) / _scale;
        bool inside = pt.X >= _x && pt.Y >= _y && pt.X < _x + _w && pt.Y < _y + _h;
        bool down = (GetAsyncKeyState(GetSystemMetrics(23) != 0 ? 0x02 : 0x01) & 0x8000) != 0;
        return new OverlayPointer(x, y, inside, down);
    }

    void UpdateClickThrough(OverlayPointer p)
    {
        bool through = !(p.Inside && _scene!.Catches(p.X, p.Y));
        // Keep catching while a button is held, so a drag on a slider that leaves the shape still works.
        if (_pressed) through = false;
        if (through == _clickThrough) return;
        _clickThrough = through;
        long ex = GetWindowLongPtrW(_hwnd, GWL_EXSTYLE).ToInt64();
        ex = through ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        SetWindowLongPtrW(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    SKRectI _wheelArea;
    void UpdateWheelArea()
    {
        if (_wheel == null || _scene == null) return;
        var b = _scene.Bounds;
        var r = new SKRectI(_x + (int)(b.Left * _scale), _y + (int)(b.Top * _scale), _x + (int)Math.Ceiling(b.Right * _scale), _y + (int)Math.Ceiling(b.Bottom * _scale));
        if (r == _wheelArea) return;
        _wheelArea = r;
        _wheel.SetArea(r.Left, r.Top, r.Right, r.Bottom);
    }

    bool _pressed, _keyboard;
    string _dropError = "";

    /// <summary>The island takes the keyboard only while you type in it (island thread).</summary>
    void SetKeyboardNow(bool on)
    {
        if (_keyboard == on) return;
        _keyboard = on;
        long ex = GetWindowLongPtrW(_hwnd, GWL_EXSTYLE).ToInt64();
        ex = on ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE;
        SetWindowLongPtrW(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
        if (on) { SetForegroundWindow(_hwnd); SetFocus(_hwnd); }
    }

    static IntPtr Proc(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        if (!s_all.TryGetValue(h, out var o)) o = s_creating;
        if (o == null || o._scene == null) return DefWindowProcW(h, msg, w, l);
        switch (msg)
        {
            case WM_SETCURSOR when (l.ToInt64() & 0xFFFF) == HTCLIENT:
            {
                GetCursorPos(out var cp);
                int kind = o._scene.CursorAt((cp.X - o._x) / o._scale, (cp.Y - o._y) / o._scale);
                SetCursor(LoadCursorW(IntPtr.Zero, kind == 1 ? 32649 /* hand */ : kind == 2 ? 32513 /* I-beam */ : 32512 /* arrow */));
                return new IntPtr(1);
            }
            case WM_MOUSEACTIVATE: return new IntPtr(o._keyboard ? MA_ACTIVATE : MA_NOACTIVATE);
            case WM_CHAR: o._scene.Char((char)w.ToInt64()); o._dirty = true; return IntPtr.Zero;
            case WM_KEYDOWN: o._scene.Key((int)w.ToInt64(), GetKeyState(0x11) < 0); o._dirty = true; return IntPtr.Zero;
            case WM_KILLFOCUS: if (o._keyboard) { o._scene.FocusLost(); o._dirty = true; } return IntPtr.Zero;
            case WM_NCHITTEST:
            {
                int sx = (short)(l.ToInt64() & 0xFFFF), sy = (short)((l.ToInt64() >> 16) & 0xFFFF);
                float x = (sx - o._x) / o._scale, y = (sy - o._y) / o._scale;
                return new IntPtr(o._pressed || o._scene.Catches(x, y) ? HTCLIENT : HTTRANSPARENT);
            }
            case WM_LBUTTONDOWN: case WM_RBUTTONDOWN:
                o._pressed = true; SetCapture(h);
                o._scene.MouseDown(X(l) / o._scale, Y(l) / o._scale, msg == WM_RBUTTONDOWN); o._dirty = true; return IntPtr.Zero;
            case WM_LBUTTONUP: case WM_RBUTTONUP:
                o._pressed = false; ReleaseCapture();
                o._scene.MouseUp(X(l) / o._scale, Y(l) / o._scale, msg == WM_RBUTTONUP); o._dirty = true; return IntPtr.Zero;
            case WM_CAPTURECHANGED: o._pressed = false; return IntPtr.Zero;
            case WM_MOUSEWHEEL: case WM_MOUSEHWHEEL:
            {
                // Wheel coordinates are screen pixels.
                int sx = (short)(l.ToInt64() & 0xFFFF), sy = (short)((l.ToInt64() >> 16) & 0xFFFF);
                int delta = (short)((w.ToInt64() >> 16) & 0xFFFF);
                o._scene.Wheel((sx - o._x) / o._scale, (sy - o._y) / o._scale, delta, msg == WM_MOUSEHWHEEL); o._dirty = true;
                return IntPtr.Zero;
            }
            case WM_DPICHANGED:
                o._scale = (w.ToInt64() & 0xFFFF) / 96f; o._dirty = true; return IntPtr.Zero;
        }
        return DefWindowProcW(h, msg, w, l);
    }

    static int X(IntPtr l) => (short)(l.ToInt64() & 0xFFFF);
    static int Y(IntPtr l) => (short)((l.ToInt64() >> 16) & 0xFFFF);

    public void Dispose()
    {
        _quit = true;
        if (_threadId != 0) PostThreadMessageW(_threadId, WM_APP, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(3000);
    }

    // ---------- Win32 ----------
    const int GWL_EXSTYLE = -20;
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    const long WS_EX_LAYERED = 0x80000;
    const uint WM_SETCURSOR = 0x20;
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr c);
    const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
    const uint WS_POPUP = 0x80000000;
    const uint WM_APP = 0x8000, WM_QUIT = 0x12, WM_NCHITTEST = 0x84, WM_MOUSEACTIVATE = 0x21, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202,
        WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A, WM_MOUSEHWHEEL = 0x20E, WM_CAPTURECHANGED = 0x215, WM_DPICHANGED = 0x2E0;
    const int HTCLIENT = 1, HTTRANSPARENT = -1, MA_NOACTIVATE = 3, SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;
    const uint PM_REMOVE = 1, QS_ALLINPUT = 0x4FF, MWMO_INPUTAVAILABLE = 4;
    const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    static readonly IntPtr HWND_TOPMOST = new(-1);

    delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX { public int cbSize; public uint style; public IntPtr lpfnWndProc; public int cbClsExtra, cbWndExtra; public IntPtr hInstance, hIcon, hCursor, hbrBackground; public string? lpszMenuName; public string lpszClassName; public IntPtr hIconSm; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassExW(ref WNDCLASSEX wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateWindowExW(long ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PeekMessageW(out MSG m, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG m);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjectsEx(uint n, IntPtr handles, uint ms, uint mask, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr h, int i);
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtrW(IntPtr h, int i, IntPtr v);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    const uint WM_CHAR = 0x102, WM_KEYDOWN = 0x100, WM_KILLFOCUS = 0x8;
    const int MA_ACTIVATE = 1;
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int k);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadCursorW(IntPtr inst, int id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
}
