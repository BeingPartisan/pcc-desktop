// What's playing, straight from Windows' media sessions (the same list the Windows
// volume flyout shows): title, artist, artwork, play state and position, plus the
// buttons. Replaces PCC's PowerShell media helper.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace Pcc.App.Island;

public sealed class MediaInfo
{
    public string Title = "", Artist = "", App = "";
    public bool Playing;
    public TimeSpan Position, Duration;
    public DateTimeOffset PositionAt;
    public BitmapSource? Art;
    public Color Tint = Color.FromRgb(40, 44, 60);
}

public sealed class MediaWatcher
{
    public event Action<MediaInfo?>? Changed;
    /// <summary>What is playing now (null: nothing).</summary>
    public MediaInfo? Current => _info;
    GlobalSystemMediaTransportControlsSessionManager? _mgr;
    GlobalSystemMediaTransportControlsSession? _session;
    MediaInfo? _info;
    string _artKey = "";

    public async Task StartAsync()
    {
        _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _mgr.CurrentSessionChanged += (_, _) => Pick();
        _mgr.SessionsChanged += (_, _) => Pick();
        Pick();
    }

    // The session Windows calls current, or else the first one playing.
    void Pick()
    {
        var s = _mgr?.GetCurrentSession();
        if (s == null) s = _mgr?.GetSessions().FirstOrDefault(x => x.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
        if (!ReferenceEquals(s, _session))
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnProps;
                _session.PlaybackInfoChanged -= OnPlayback;
                _session.TimelinePropertiesChanged -= OnTimeline;
            }
            _session = s;
            _artKey = "";
            if (s != null)
            {
                s.MediaPropertiesChanged += OnProps;
                s.PlaybackInfoChanged += OnPlayback;
                s.TimelinePropertiesChanged += OnTimeline;
            }
        }
        _ = Refresh();
    }

    void OnProps(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => _ = Refresh();
    void OnPlayback(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => _ = Refresh();
    void OnTimeline(GlobalSystemMediaTransportControlsSession s, TimelinePropertiesChangedEventArgs e) => _ = Refresh();

    async Task Refresh()
    {
        var s = _session;
        if (s == null) { _info = null; Raise(); return; }
        try
        {
            var props = await s.TryGetMediaPropertiesAsync();
            var pb = s.GetPlaybackInfo();
            var tl = s.GetTimelineProperties();
            var info = new MediaInfo
            {
                Title = props?.Title ?? "",
                Artist = props?.Artist ?? "",
                App = s.SourceAppUserModelId ?? "",
                Playing = pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                Position = tl?.Position ?? TimeSpan.Zero,
                Duration = tl != null ? tl.EndTime - tl.StartTime : TimeSpan.Zero,
                PositionAt = tl?.LastUpdatedTime ?? DateTimeOffset.Now,
            };
            // Artwork only reloads when the song changes.
            string key = info.Title + "\u0001" + info.Artist;
            if (key == _artKey && _info != null) { info.Art = _info.Art; info.Tint = _info.Tint; }
            else if (props?.Thumbnail != null)
            {
                _artKey = key;
                try
                {
                    using var ras = await props.Thumbnail.OpenReadAsync();
                    using var stream = ras.AsStreamForRead();
                    var ms = new MemoryStream();
                    await stream.CopyToAsync(ms);
                    ms.Position = 0;
                    var bmp = new BitmapImage();
                    bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.DecodePixelWidth = 160; bmp.StreamSource = ms; bmp.EndInit();
                    bmp.Freeze();
                    info.Art = bmp;
                    info.Tint = AverageColour(bmp);
                }
                catch { }
            }
            if (string.IsNullOrWhiteSpace(info.Title)) { _info = null; Raise(); return; }
            _info = info;
            Raise();
        }
        catch { }
    }

    void Raise()
    {
        var i = _info;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() => Changed?.Invoke(i)));
    }

    public void Toggle() => _ = _session?.TryTogglePlayPauseAsync();
    public void Next() => _ = _session?.TrySkipNextAsync();
    public void Previous() => _ = _session?.TrySkipPreviousAsync();

    // The artwork's average colour, a little richer, for the card's background.
    static Color AverageColour(BitmapSource src)
    {
        var small = new TransformedBitmap(src, new ScaleTransform(24.0 / src.PixelWidth, 24.0 / src.PixelHeight));
        var conv = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        double r = 0, g = 0, b = 0, n = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            // favour colourful pixels over greys
            int max = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), min = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
            double weight = 0.2 + (max - min) / 255.0;
            b += px[i] * weight; g += px[i + 1] * weight; r += px[i + 2] * weight; n += weight;
        }
        return Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }
}
