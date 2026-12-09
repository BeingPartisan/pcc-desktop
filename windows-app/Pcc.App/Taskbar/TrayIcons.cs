// PCC's own notification area, as NotchPixel does it: ManagedShell (Cairo Desktop's open-source shell library)
// becomes the place apps send their tray icons to, so PCC can draw them on its bar and click them for the app,
// without bringing Windows' taskbar up. Icons Windows is set to show sit on the bar; the rest are behind the arrow.
// Wi-Fi, sound and battery are left out: the bar's own quick button covers them.
// When PCC's taskbar goes off (or PCC quits), the tray is handed back and apps put their icons in Windows' tray again.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.WindowsTray;
using Microsoft.Win32;
using Pcc.Core;

namespace Pcc.App.Taskbar;

/// <summary>One tray icon as the bar shows it.</summary>
public sealed record TrayItem(string Key, ImageSource? Icon, string Title, bool OnBar);

internal sealed class TrayIcons : IDisposable
{
    readonly Log _log;
    TrayService? _svc;
    NotificationArea? _area;
    HashSet<string> _promoted = new(StringComparer.OrdinalIgnoreCase);
    DispatcherOperation? _pending;

    // Windows' own network, sound and battery icons.
    static readonly HashSet<Guid> System = [new("7820ae73-23e3-4229-82c1-e41cb67d5b9c"), new("7820ae74-23e3-4229-82c1-e41cb67d5b9c"), new("7820ae75-23e3-4229-82c1-e41cb67d5b9c")];
    // Icons with no click message of their own: open this instead.
    static readonly Dictionary<string, string> Instead = new(StringComparer.OrdinalIgnoreCase) { ["SecurityHealthSystray.exe"] = "windowsdefender:" };

    public event Action? Changed;
    public bool Running => _area != null && !_area.IsFailed;

    public TrayIcons(Log log) { _log = log; }

    public void Start()
    {
        if (_area != null) return;
        try
        {
            _svc = new TrayService();
            _area = new NotificationArea(Array.Empty<string>(), _svc, new ExplorerTrayService()) { TrayIcons = new ObservableCollection<NotifyIcon>() };
            _area.Initialize();
            if (_area.IsFailed) _log.Warn("taskbar", "the notification area could not start; tray icons will not show");
            _area.TrayIcons.CollectionChanged += OnIcons;
            foreach (var i in _area.TrayIcons) i.PropertyChanged += OnIcon;
            ReadPromoted();
            _log.Info("taskbar", "tray icons: PCC's bar shows them");
        }
        catch (Exception ex) { _log.Warn("taskbar", "the notification area would not start: " + ex.Message); _area = null; }
    }

    void OnIcons(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems != null) foreach (NotifyIcon i in e.NewItems) i.PropertyChanged += OnIcon;
        if (e.OldItems != null) foreach (NotifyIcon i in e.OldItems) i.PropertyChanged -= OnIcon;
        Soon();
    }

    void OnIcon(object? s, PropertyChangedEventArgs e) => Soon();

    // Many changes come at once (an app animating its icon): tell the bar once per pass.
    void Soon()
    {
        if (_pending != null) return;
        _pending = Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _pending = null; Changed?.Invoke(); });
    }

    /// <summary>Which icons Windows 11 is set to show on its taskbar (Settings › Personalisation › Taskbar › Other system tray icons).</summary>
    public void ReadPromoted()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (root != null)
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    if (k?.GetValue("IsPromoted") is not int p || p == 0) continue;
                    var key = PromotedKey(k.GetValue("ExecutablePath") as string, k.GetValue("IconGuid") as string, k.GetValue("UID") as int?);
                    if (key != null) set.Add(key);
                }
        }
        catch (Exception ex) { _log.Warn("taskbar", "which tray icons show could not be read: " + ex.Message); }
        if (!set.SetEquals(_promoted)) { _promoted = set; Soon(); }
    }

    static string FileName(string? path) => string.IsNullOrEmpty(path) ? "" : Path.GetFileName(path).ToLowerInvariant();

    static string? PromotedKey(string? exe, string? guid, int? uid)
    {
        if (!string.IsNullOrEmpty(guid) && Guid.TryParse(guid, out var g) && g != Guid.Empty) return "id:" + g.ToString("D");
        return uid is int u && FileName(exe) != "" ? "file:" + FileName(exe) + "|" + (uint)u : null;
    }

    static string IconKey(NotifyIcon i) => i.GUID != Guid.Empty ? "id:" + i.GUID.ToString("D") : "file:" + FileName(i.Path) + "|" + i.UID;

    public string Describe() => _area == null ? "off" : $"failed={_area.IsFailed} all={_area.TrayIcons.Count} [" + string.Join("; ", _area.TrayIcons.Select(i => $"{i.Title}|{FileName(i.Path)}|hidden={i.IsHidden}|cb={i.CallbackMessage}|{IconKey(i)}|promoted={_promoted.Contains(IconKey(i))}")) + "]";

    public List<TrayItem> Items()
    {
        if (_area == null) return [];
        return _area.TrayIcons
            .Where(i => !i.IsHidden && !System.Contains(i.GUID))
            .Select(i => new TrayItem(IconKey(i), i.Icon, string.IsNullOrWhiteSpace(i.Title) ? Path.GetFileNameWithoutExtension(i.Path ?? "") : i.Title, _promoted.Contains(IconKey(i))))
            .ToList();
    }

    [DllImport("user32.dll")] static extern uint GetDoubleClickTime();

    /// <summary>Clicks an icon for its app: where it is on screen (pixels) tells the app where to open its menu.</summary>
    public void Click(string key, MouseButton button, Rect at)
    {
        var icon = _area?.TrayIcons.FirstOrDefault(i => IconKey(i) == key);
        if (icon == null) return;
        try
        {
            if (Instead.TryGetValue(Path.GetFileName(icon.Path ?? ""), out var uri)) { Open(uri); return; }
            if (icon.CallbackMessage == 0)
            {
                if (button == MouseButton.Left && !string.IsNullOrEmpty(icon.Path)) Open(icon.Path!);
                else _log.Info("taskbar", $"the tray icon \"{icon.Title}\" can't be clicked from PCC's taskbar");
                return;
            }
            icon.Placement = new ManagedShell.Interop.NativeMethods.Rect { Left = (int)at.Left, Top = (int)at.Top, Right = (int)at.Right, Bottom = (int)at.Bottom };
            uint mouse = (uint)((((int)(at.Y + at.Height / 2) & 0xFFFF) << 16) | ((int)(at.X + at.Width / 2) & 0xFFFF));
            int dbl = (int)GetDoubleClickTime();
            icon.IconMouseDown(button, mouse, dbl);
            icon.IconMouseUp(button, mouse, dbl);
        }
        catch (Exception ex) { _log.Warn("taskbar", "tray icon click: " + ex.Message); }
    }

    static void Open(string what)
    {
        try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); } catch { }
    }

    /// <summary>Tells apps where the tray is (some place their pop-ups by it).</summary>
    public void SetBar(Rect screen)
    {
        try
        {
            _area?.SetTrayHostSizeData(new TrayHostSizeData
            {
                edge = ManagedShell.Interop.NativeMethods.ABEdge.ABE_BOTTOM,
                rc = new ManagedShell.Interop.NativeMethods.Rect { Left = (int)screen.Left, Top = (int)screen.Top, Right = (int)screen.Right, Bottom = (int)screen.Bottom },
            });
        }
        catch { }
    }

    static void Call(object? o, string method) => o?.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(o, null);

    /// <summary>Hands the tray back: apps are told to put their icons in Windows' tray again (as NotchPixel does it).</summary>
    public void Dispose()
    {
        var area = _area; var svc = _svc;
        _area = null; _svc = null;
        if (area == null) return;
        int n = area.TrayIcons.Count;
        area.TrayIcons.CollectionChanged -= OnIcons;
        try
        {
            Call(svc, "Suspend");
            var field = typeof(NotificationArea).GetField("shellServiceObject", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field != null && svc != null)
            {
                (field.GetValue(area) as IDisposable)?.Dispose();
                Call(svc, "DestroyWindows");
                _log.Info("taskbar", $"tray handed back; {n} apps told to show their icons in Windows' tray");
                return;
            }
        }
        catch (Exception ex) { _log.Warn("taskbar", "handing the tray back: " + ex.Message); }
        try { area.Dispose(); } catch { }
    }
}
