// The island's Launcher tab: your pinned apps in a row, one click to open.
// Drop an app, a shortcut, a file or a folder on the tab to pin it; hover one and press × to unpin.
// Starts with a few of Windows' own handy apps, plus Snip (Windows' screenshot tool).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pcc.Core;

namespace Pcc.App.Island;

public sealed class IslandLauncher : IIslandTab
{
    /// <summary>A pinned thing: a path (app, shortcut, file, folder) or a Windows link (ms-settings:), with a Lucide icon for links.</summary>
    public sealed record Pin(string Name, string Target, string? Icon = null);

    const int Max = 24;
    readonly string _file;
    readonly Log _log;
    readonly List<Pin> _pins = new();
    int _version;

    public string[] Tabs => ["launcher"];
    public event Action? Changed;

    public IslandLauncher(string file, Log log)
    {
        _file = file; _log = log;
        try
        {
            if (File.Exists(file)) _pins.AddRange(JsonSerializer.Deserialize<List<Pin>>(File.ReadAllText(file)) ?? []);
            else _pins.AddRange(Defaults());
        }
        catch (Exception ex) { _log.Warn("launcher", "couldn't read pinned apps: " + ex.Message); _pins.AddRange(Defaults()); }
    }

    static IEnumerable<Pin> Defaults()
    {
        yield return new Pin("Snip", "ms-screenclip:", "Scissors");
        yield return new Pin("Files", "explorer.exe", "Folder");
        yield return new Pin("Settings", "ms-settings:", "Settings");
        string sys = Environment.SystemDirectory;
        if (File.Exists(Path.Combine(sys, "calc.exe"))) yield return new Pin("Calculator", "calc.exe", "Calculator");
        if (File.Exists(Path.Combine(sys, "Taskmgr.exe"))) yield return new Pin("Task Manager", "taskmgr.exe", "Activity");
        yield return new Pin("Notepad", "notepad.exe", "NotebookPen");
    }

    void Save()
    {
        try { File.WriteAllText(_file, JsonSerializer.Serialize(_pins)); } catch (Exception ex) { _log.Warn("launcher", "couldn't save pinned apps: " + ex.Message); }
        _version++;
        Changed?.Invoke();
    }

    /// <summary>Things dropped on the Launcher tab get pinned.</summary>
    public void PinPaths(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (_pins.Any(x => string.Equals(x.Target, p, StringComparison.OrdinalIgnoreCase))) continue;
            string name = Directory.Exists(p) ? new DirectoryInfo(p).Name : Path.GetFileNameWithoutExtension(p);
            _pins.Add(new Pin(name, p));
        }
        while (_pins.Count > Max) _pins.RemoveAt(0);
        Save();
    }

    void Unpin(Pin p) { _pins.Remove(p); Save(); }

    void Open(Pin p)
    {
        try { Process.Start(new ProcessStartInfo(p.Target) { UseShellExecute = true }); }
        catch (Exception ex) { _log.Warn("launcher", $"couldn't open {p.Name}: {ex.Message}"); }
    }

    public string Key(string tab) => $"launcher{_version}";

    public void Build(string tab, IslandWindow w, UIElementCollection body)
    {
        if (_pins.Count == 0)
        {
            w.Empty("GripHorizontal", "Nothing pinned", "Drop an app or a shortcut here to pin it.");
            return;
        }
        if (_pins.Count <= 6)
        {
            // Up to six: spread evenly across the island.
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 6, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var p in _pins) grid.Children.Add(Tile(w, p));
            body.Add(grid);
        }
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var p in _pins) row.Children.Add(Tile(w, p));
            body.Add(IslandShelf.Sideways(row));
        }
        body.Add(new TextBlock { Text = "Drop an app here to pin it", FontSize = 11, Foreground = (Brush)w.FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) });
    }

    UIElement Tile(IslandWindow w, Pin p)
    {
        var tile = new Border { Width = 58, Height = 74, CornerRadius = new CornerRadius(14), Background = Brushes.Transparent, Margin = new Thickness(0, 0, _pins.Count <= 6 ? 0 : 4, 0), Cursor = Cursors.Hand, ToolTip = p.Target.StartsWith("ms-") ? p.Name : p.Target };
        var g = new Grid();
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var face = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Tones.Tile), HorizontalAlignment = HorizontalAlignment.Center };
        var img = p.Icon == null ? IslandShelf.ShellIcon(p.Target) : null;
        face.Child = img != null
            ? new Image { Source = img, Width = 28, Height = 28 }
            : new Icon { Kind = p.Icon ?? "AppWindow", Size = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(face);
        s.Children.Add(new TextBlock { Text = p.Name, FontSize = 10.5, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 56, Margin = new Thickness(0, 5, 0, 0) });
        g.Children.Add(s);
        var x = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Tones.Chip), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 4, 0),
            Child = new Icon { Kind = "X", Size = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, Visibility = Visibility.Collapsed, ToolTip = "Unpin" };
        x.MouseLeftButtonUp += (_, e) => { e.Handled = true; Unpin(p); };
        g.Children.Add(x);
        tile.Child = g;
        tile.MouseEnter += (_, _) => { face.Background = new SolidColorBrush(Tones.TileHover); x.Visibility = Visibility.Visible; };
        tile.MouseLeave += (_, _) => { face.Background = new SolidColorBrush(Tones.Tile); x.Visibility = Visibility.Collapsed; };
        tile.MouseLeftButtonUp += (_, e) => { e.Handled = true; Open(p); };
        return tile;
    }
}
