// A live look at your camera for the Call tab ("Check camera"). It opens the camera in shared mode,
// so it works even while a call app is using it, and only while you're looking: it's released the
// moment you close it or leave the tab.
using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed class CameraMirror
{
    readonly Log _log;
    MediaCapture? _capture;
    MediaFrameReader? _reader;
    WriteableBitmap? _bitmap;
    byte[] _pixels = [];
    bool _busy, _starting;
    DateTime _lastFrame;

    /// <summary>The picture, filled in as frames arrive.</summary>
    public System.Windows.Controls.Image View { get; } = new() { Stretch = Stretch.UniformToFill };
    public bool On => _capture != null || _starting;
    /// <summary>Empty, or why the camera couldn't open.</summary>
    public string Problem { get; private set; } = "";
    public event Action? Changed;

    public CameraMirror(Log log) { _log = log; }

    public async Task StartAsync()
    {
        if (On) return;
        _starting = true; Problem = ""; _toldFormat = false; Changed?.Invoke();
        try
        {
            var groups = await MediaFrameSourceGroup.FindAllAsync();
            var group = groups.FirstOrDefault(g => g.SourceInfos.Any(s => s.SourceKind == MediaFrameSourceKind.Color));
            if (group == null) { Problem = "No camera found"; return; }
            // Its own control first (best picture); shared when a call app already has the camera.
            foreach (var mode in new[] { MediaCaptureSharingMode.ExclusiveControl, MediaCaptureSharingMode.SharedReadOnly })
            {
                try
                {
                    _capture = new MediaCapture();
                    await _capture.InitializeAsync(new MediaCaptureInitializationSettings
                    {
                        SourceGroup = group,
                        SharingMode = mode,
                        MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                        StreamingCaptureMode = StreamingCaptureMode.Video,
                    });
                    break;
                }
                catch (UnauthorizedAccessException) { throw; }
                catch (Exception ex) when (mode == MediaCaptureSharingMode.ExclusiveControl) { _log.Info("call", "camera busy, sharing it: " + ex.Message); try { _capture?.Dispose(); } catch { } _capture = null; }
            }
            if (_capture == null) throw new InvalidOperationException("no camera");
            var source = _capture.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color && s.Info.MediaStreamType == Windows.Media.Capture.MediaStreamType.VideoPreview)
                      ?? _capture.FrameSources.Values.First(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
            _reader = await _capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            _reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            _reader.FrameArrived += OnFrame;
            var status = await _reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success) { _log.Warn("call", "camera reader: " + status); Problem = "The camera couldn't be opened"; Stop(); return; }
            _frames = 0;
            _ = Task.Delay(4000).ContinueWith(_ => { if (_reader != null && _frames == 0) _log.Warn("call", "camera: no frames after 4 s"); });
        }
        catch (UnauthorizedAccessException) { Problem = "Camera access is off in Windows"; Stop(); }
        catch (Exception ex) { Problem = "The camera couldn't be opened"; _log.Warn("call", "camera: " + ex.Message); Stop(); }
        finally { _starting = false; Changed?.Invoke(); }
    }

    public void Stop()
    {
        var r = _reader; var c = _capture;
        _reader = null; _capture = null;
        if (r != null) { r.FrameArrived -= OnFrame; _ = r.StopAsync().AsTask().ContinueWith(_ => r.Dispose()); }
        if (c != null) _ = Task.Delay(300).ContinueWith(_ => { try { c.Dispose(); } catch { } });
        _bitmap = null;
        View.Source = null;
        Changed?.Invoke();
    }

    int _frames;
    bool _toldFormat;

    void OnFrame(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (_busy || DateTime.Now - _lastFrame < TimeSpan.FromMilliseconds(50)) return;   // ~20 frames a second is plenty
        using var frame = sender.TryAcquireLatestFrame();
        var vf = frame?.VideoMediaFrame;
        if (vf == null) return;
        SoftwareBitmap? owned = null;
        var sb = vf.SoftwareBitmap;
        try
        {
            // Some cameras (and shared mode) hand over a GPU picture instead: copy it out.
            if (sb == null && vf.Direct3DSurface != null) sb = owned = SoftwareBitmap.CreateCopyFromSurfaceAsync(vf.Direct3DSurface).AsTask().GetAwaiter().GetResult();
            if (sb == null) return;
            _frames++;
            if (!_toldFormat) { _toldFormat = true; _log.Info("call", $"camera frames: {sb.PixelWidth}x{sb.PixelHeight} {sb.BitmapPixelFormat}"); }
            using var bgra = sb.BitmapPixelFormat == BitmapPixelFormat.Bgra8 && sb.BitmapAlphaMode != BitmapAlphaMode.Straight
                ? SoftwareBitmap.Copy(sb) : SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
            int w = bgra.PixelWidth, h = bgra.PixelHeight;
            if (_pixels.Length != w * h * 4) _pixels = new byte[w * h * 4];
            bgra.CopyToBuffer(_pixels.AsBuffer());
            _busy = true;
            _lastFrame = DateTime.Now;
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (_reader == null) return;
                    if (_bitmap == null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
                    {
                        _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null);
                        View.Source = _bitmap;
                    }
                    _bitmap.WritePixels(new Int32Rect(0, 0, w, h), _pixels, w * 4, 0);
                }
                finally { _busy = false; }
            }));
        }
        catch (Exception ex) { _busy = false; if (_frames < 3) _log.Warn("call", "camera frame: " + ex.Message); }
        finally { owned?.Dispose(); }
    }
}
