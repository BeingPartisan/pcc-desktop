// Settings > Island > Blur behind it: Windows' own frosted glass behind the island's shape. The island
// window asks DWM for the "host backdrop" (the blurred desktop behind it, as acrylic uses), and a Windows
// composition visual under the island's own drawing paints it, clipped to a rounded rectangle that follows
// the shape every frame (antialiased, so no square blur box shows). The island draws its body partly
// see-through on top, which tints the glass. Lives on the island's thread, one per island window.
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Pcc.App.Island2;

sealed class IslandBackdrop : IDisposable
{
    readonly Compositor _comp;
    readonly DesktopWindowTarget _target;
    readonly SpriteVisual _glass;
    readonly CompositionRoundedRectangleGeometry _shape;
    (Vector2 At, Vector2 Size, float Radius, float Alpha) _last = (default, default, -1, -1);
    static IntPtr s_queue;   // one dispatcher queue per thread is all Windows composition needs

    IslandBackdrop(IntPtr hwnd)
    {
        _comp = new Compositor();
        var interop = WinRT.CastExtensions.As<ICompositorDesktopInterop>(_comp);
        // Not topmost: the island's own DirectComposition drawing (topmost) stays above the glass.
        IntPtr raw = interop.CreateDesktopWindowTarget(hwnd, false);
        try { _target = DesktopWindowTarget.FromAbi(raw); }
        finally { Marshal.Release(raw); }
        _glass = _comp.CreateSpriteVisual();
        _glass.Brush = _comp.CreateHostBackdropBrush();
        _shape = _comp.CreateRoundedRectangleGeometry();
        _glass.Clip = _comp.CreateGeometricClip(_shape);
        _glass.IsVisible = false;
        _target.Root = _glass;
    }

    /// <summary>Makes the glass for an island window (on its thread), or null with the reason when Windows won't.</summary>
    public static IslandBackdrop? Create(IntPtr hwnd, out string why)
    {
        why = "";
        try
        {
            if (Environment.OSVersion.Version.Build < 22000) { why = "needs Windows 11"; return null; }
            EnsureQueue();
            int on = 1;
            int hr = DwmSetWindowAttribute(hwnd, 17 /* DWMWA_USE_HOSTBACKDROPBRUSH */, ref on, 4);
            if (hr != 0) { why = $"Windows refused the backdrop (0x{hr:X8})"; return null; }
            return new IslandBackdrop(hwnd);
        }
        catch (Exception e) { why = e.Message; return null; }
    }

    /// <summary>Puts the glass under the island: window-relative physical pixels, corner radius, opacity (0 hides it).</summary>
    public void Update(SKRect r, float radius, float alpha)
    {
        bool on = alpha > 0.005f && r.Width >= 1 && r.Height >= 1;
        var at = new Vector2(MathF.Round(r.Left), MathF.Round(r.Top));
        var size = new Vector2(MathF.Round(r.Right) - at.X, MathF.Round(r.Bottom) - at.Y);
        float rad = MathF.Round(radius * 2) / 2, a = on ? MathF.Round(alpha * 50) / 50 : 0;
        var now = (on ? at : default, on ? size : default, on ? rad : 0, a);
        if (now == _last) return;
        _last = now;
        _glass.IsVisible = on;
        if (!on) return;
        _glass.Offset = new Vector3(at, 0);
        _glass.Size = size;
        _glass.Opacity = a;
        _shape.Size = size;
        _shape.CornerRadius = new Vector2(rad, rad);
    }

    public void Dispose()
    {
        try
        {
            _target.Root = null;
            _glass.Dispose(); _shape.Dispose(); _target.Dispose(); _comp.Dispose();
        }
        catch { }
    }

    static void EnsureQueue()
    {
        if (Windows.System.DispatcherQueue.GetForCurrentThread() != null) return;
        var o = new DispatcherQueueOptions { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2 /* this thread */, ApartmentType = 0 /* COM as it is */ };
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(o, out s_queue));
    }

    [StructLayout(LayoutKind.Sequential)] struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }
    [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop
    {
        IntPtr CreateDesktopWindowTarget(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost);
        void EnsureOnThread(uint threadId);
    }
}
