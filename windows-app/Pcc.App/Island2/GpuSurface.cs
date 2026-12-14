// The island's drawing surface, the way NotchPixel builds its own: Skia draws on the graphics card
// (Direct3D 12) into a composition swap chain with premultiplied alpha, and DirectComposition shows
// it in the window. Nothing goes through the CPU or a redirection bitmap, so every frame is cheap and
// the edges are see-through per pixel. One per island window; used only on the island's own thread.
using System;
using System.Runtime.InteropServices;
using SkiaSharp;
using Vortice.Direct3D;
using Vortice.Direct3D12;
using Vortice.DirectComposition;
using Vortice.DXGI;

namespace Pcc.App.Island2;

sealed class GpuSurface : IDisposable
{
    const Format Fmt = Format.B8G8R8A8_UNorm;
    const int Buffers = 2;

    readonly IDXGIFactory4 _factory;
    readonly IDXGIAdapter1 _adapter;
    readonly ID3D12Device2 _device;
    readonly ID3D12CommandQueue _queue;
    readonly ID3D12Fence _fence;
    readonly IntPtr _fenceEvent;
    readonly GRVorticeD3DBackendContext _backend;
    readonly GRContext _gr;
    readonly ID3D12CommandAllocator[] _alloc = new ID3D12CommandAllocator[Buffers];
    readonly ID3D12GraphicsCommandList _list;
    IDXGISwapChain1 _swap;
    IDXGISwapChain3 _swap3;
    IntPtr _waitable;
    readonly ID3D12Resource?[] _back = new ID3D12Resource?[Buffers];
    readonly GRBackendRenderTarget?[] _targets = new GRBackendRenderTarget?[Buffers];
    readonly GRVorticeD3DTextureResourceInfo?[] _infos = new GRVorticeD3DTextureResourceInfo?[Buffers];
    readonly SKSurface?[] _surfaces = new SKSurface?[Buffers];
    readonly ulong[] _frameFence = new ulong[Buffers];
    ulong _fenceValue;
    readonly IDCompositionDesktopDevice _dcomp;
    readonly IDCompositionTarget _target;
    readonly IDCompositionVisual2 _visual;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public string Adapter { get; }

    public GpuSurface(IntPtr hwnd, int width, int height)
    {
        Width = Math.Max(1, width); Height = Math.Max(1, height);
        _factory = DXGI.CreateDXGIFactory2<IDXGIFactory4>(false);
        _adapter = PickAdapter(_factory);
        Adapter = _adapter.Description1.Description.Trim();
        _device = D3D12.D3D12CreateDevice<ID3D12Device2>(_adapter, FeatureLevel.Level_11_0);
        _queue = _device.CreateCommandQueue(CommandListType.Direct, CommandQueuePriority.Normal);
        _fence = _device.CreateFence(0);
        _fenceEvent = CreateEventW(IntPtr.Zero, false, false, null);
        _backend = new GRVorticeD3DBackendContext { Adapter = _adapter, Device = _device, Queue = _queue };
        _gr = GRContext.CreateDirect3D(_backend) ?? throw new InvalidOperationException("Skia could not use the graphics card.");
        _gr.SetResourceCacheLimit(16 * 1024 * 1024);
        for (int i = 0; i < Buffers; i++) _alloc[i] = _device.CreateCommandAllocator(CommandListType.Direct);
        _list = _device.CreateCommandList<ID3D12GraphicsCommandList>(CommandListType.Direct, _alloc[0]);
        _list.Close();

        (_swap, _swap3, _waitable) = MakeSwapChain();
        GetBuffers();

        Marshal.ThrowExceptionForHR(DCompositionCreateDevice2(IntPtr.Zero, typeof(IDCompositionDesktopDevice).GUID, out var dev));
        _dcomp = new IDCompositionDesktopDevice(dev);
        _dcomp.CreateTargetForHwnd(hwnd, true, out _target).CheckError();
        _visual = _dcomp.CreateVisual();
        _visual.SetContent(_swap).CheckError();
        _target.SetRoot(_visual).CheckError();
        _dcomp.Commit().CheckError();
    }

    static IDXGIAdapter1 PickAdapter(IDXGIFactory4 f)
    {
        // The card Windows prefers for this app (the fast one on laptops with two), else the first real one.
        using var f6 = f.QueryInterfaceOrNull<IDXGIFactory6>();
        for (uint i = 0; ; i++)
        {
            IDXGIAdapter1? a = null;
            bool ok = f6 != null
                ? f6.EnumAdapterByGpuPreference(i, GpuPreference.HighPerformance, out a).Success
                : f.EnumAdapters1(i, out a).Success;
            if (!ok || a == null) break;
            if ((a.Description1.Flags & AdapterFlags.Software) == 0) return a;
            a.Dispose();
        }
        f.EnumWarpAdapter(out IDXGIAdapter1? warp).CheckError();
        return warp!;
    }

    (IDXGISwapChain1, IDXGISwapChain3, IntPtr) MakeSwapChain()
    {
        var desc = new SwapChainDescription1
        {
            Width = (uint)Width, Height = (uint)Height, Format = Fmt, Stereo = false,
            SampleDescription = new SampleDescription(1, 0), BufferUsage = Usage.RenderTargetOutput,
            BufferCount = Buffers, Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipSequential,
            AlphaMode = AlphaMode.Premultiplied, Flags = SwapChainFlags.FrameLatencyWaitableObject,
        };
        var sc = _factory.CreateSwapChainForComposition(_queue, desc);
        using var sc2 = sc.QueryInterface<IDXGISwapChain2>();
        sc2.MaximumFrameLatency = 1;
        return (sc, sc.QueryInterface<IDXGISwapChain3>(), sc2.FrameLatencyWaitableObject);
    }

    void GetBuffers()
    {
        for (int i = 0; i < Buffers; i++) _back[i] = _swap.GetBuffer<ID3D12Resource>((uint)i);
    }

    void DropBuffers()
    {
        for (int i = 0; i < Buffers; i++)
        {
            _surfaces[i]?.Dispose(); _surfaces[i] = null;
            _targets[i]?.Dispose(); _targets[i] = null;
            _infos[i]?.Dispose(); _infos[i] = null;
            _back[i]?.Dispose(); _back[i] = null;
            _frameFence[i] = 0;
        }
    }

    SKSurface Surface(int i)
    {
        if (_surfaces[i] is { } s) return s;
        _infos[i] = new GRVorticeD3DTextureResourceInfo
        {
            Resource = _back[i]!, ResourceState = ResourceStates.RenderTarget, Format = Fmt, LevelCount = 1, SampleCount = 1,
        };
        _targets[i] = new GRBackendRenderTarget(Width, Height, _infos[i]!);
        return _surfaces[i] = SKSurface.Create(_gr, _targets[i]!, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888,
            new SKSurfaceProperties(SKPixelGeometry.Unknown)) ?? throw new InvalidOperationException("Skia could not draw into the window.");
    }

    void Barrier(int i, ResourceStates from, ResourceStates to)
    {
        _list.Reset(_alloc[i]);
        _list.ResourceBarrierTransition(_back[i]!, from, to);
        _list.Close();
        _queue.ExecuteCommandList(_list);
    }

    void WaitFence(ulong value)
    {
        if (value == 0 || _fence.CompletedValue >= value) return;
        _fence.SetEventOnCompletion(value, _fenceEvent);
        WaitForSingleObject(_fenceEvent, 500);
    }

    /// <summary>Draws one frame (the canvas is cleared to transparent first) and shows it at the next screen refresh.</summary>
    public void Render(Action<SKCanvas> draw)
    {
        if (_waitable != IntPtr.Zero) WaitForSingleObject(_waitable, 100);
        int i = (int)_swap3.CurrentBackBufferIndex;
        WaitFence(_frameFence[i]);
        _alloc[i].Reset();
        Barrier(i, ResourceStates.Common, ResourceStates.RenderTarget);
        var canvas = Surface(i).Canvas;
        canvas.Clear(SKColors.Transparent);
        int save = canvas.Save();
        try { draw(canvas); }
        finally { canvas.RestoreToCount(save); }
        _gr.Flush();
        _gr.Submit();
        Barrier(i, ResourceStates.RenderTarget, ResourceStates.Common);
        _swap.Present(1, PresentFlags.None);
        _queue.Signal(_fence, ++_fenceValue);
        _frameFence[i] = _fenceValue;
    }

    public void Resize(int width, int height)
    {
        width = Math.Max(1, width); height = Math.Max(1, height);
        if (width == Width && height == Height) return;
        WaitIdle();
        DropBuffers();
        _gr.PurgeResources();
        Width = width; Height = height;
        var r = _swap.ResizeBuffers(Buffers, (uint)width, (uint)height, Fmt, SwapChainFlags.FrameLatencyWaitableObject);
        if (r.Failure)
        {
            if (_waitable != IntPtr.Zero) CloseHandle(_waitable);
            _swap3.Dispose(); _swap.Dispose();
            (_swap, _swap3, _waitable) = MakeSwapChain();
            _visual.SetContent(_swap).CheckError();
            _dcomp.Commit().CheckError();
        }
        GetBuffers();
    }

    void WaitIdle()
    {
        _gr.Flush(); _gr.Submit(true);
        _queue.Signal(_fence, ++_fenceValue);
        WaitFence(_fenceValue);
    }

    /// <summary>Makes an image Skia can draw quickly on this card (for album art and app icons).</summary>
    public SKImage? Upload(SKImage? image) => image?.ToTextureImage(_gr);

    public GRContext Context => _gr;

    public void Dispose()
    {
        try { WaitIdle(); } catch { }
        DropBuffers();
        _visual.Dispose(); _target.Dispose(); _dcomp.Dispose();
        if (_waitable != IntPtr.Zero) CloseHandle(_waitable);
        _swap3.Dispose(); _swap.Dispose();
        _gr.Dispose(); _backend.Dispose();
        _list.Dispose();
        foreach (var a in _alloc) a.Dispose();
        _fence.Dispose(); CloseHandle(_fenceEvent);
        _queue.Dispose(); _device.Dispose(); _adapter.Dispose(); _factory.Dispose();
    }

    [DllImport("dcomp.dll")] static extern int DCompositionCreateDevice2(IntPtr renderingDevice, in Guid iid, out IntPtr device);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateEventW(IntPtr sa, bool manual, bool initial, string? name);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
}
