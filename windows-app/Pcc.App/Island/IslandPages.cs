// The island's Today, Messages and Mail pages and its text box, built from Pcc.Core.Island.IslandView.
// Pages are rebuilt only when what they show changes (so a hovered button isn't swapped under the pointer).
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pcc.App.Platform;
using Pcc.Core.Island;

namespace Pcc.App.Island;

public partial class IslandWindow
{
    string _pageKey = "";

    void RenderPage()
    {
        RenderMusic();
        bool composeHere = _lastTab is "today" or "messages";
        RenderCompose(composeHere);
        if (_lastTab is "music" or "controls") return;
        // Rebuild only when the text changes.
        var v = _view;
        string key = _lastTab + "|" + System.Text.Json.JsonSerializer.Serialize(new
        {
            u = v.Update?.ToString(), n = v.Nudge?.ToString(), v.MessagesLabel, m = v.Messages.Select(x => x.ToString()), v.MessagesMore,
            p = v.Presence.Select(x => x.ToString()), c = v.Countdowns.Select(x => x.ToString()), v.TimerLabel, v.TimerTime, v.TimerButton,
            k = v.Class?.ToString(), ma = v.Mail?.ToString(), w = v.Workspaces.Select(x => x.Id + x.Name), v.Quote,
            d = DateTime.Now.ToString("yyyyMMdd"), x = ExtraPageKey(), r = _lastTab == "today" ? $"{Reminders?.Version}|{DateTime.Now:HHmm}|{StatsKey()}|{WeatherJson()}" : "",
        });
        if (key == _pageKey) return;
        _pageKey = key;
        PageBody.Children.Clear();
        switch (_lastTab)
        {
            case "today": BuildToday(v); break;
            case "messages": BuildMessages(v); break;
            case "mail": BuildMail(v); break;
            default: BuildExtraPage(_lastTab); break;
        }
    }

    // --- little builders ---

    TextBlock Label(string text) => new() { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(4, 10, 0, 5), TextTrimming = TextTrimming.CharacterEllipsis };
    static TextBlock Big(string text, double size = 14.5) => new() { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    TextBlock Small(string text) => new() { Text = text, FontSize = 12, Foreground = (Brush)FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis };

    Border Card(UIElement content, Action? click = null)
    {
        var b = new Border { Background = (Brush)FindResource("Card"), CornerRadius = new CornerRadius(16), Padding = new Thickness(13, 10, 13, 10), Margin = new Thickness(0, 0, 0, 7), Child = content };
        if (click != null)
        {
            b.Cursor = Cursors.Hand;
            b.MouseEnter += (_, _) => b.Background = new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x29));
            b.MouseLeave += (_, _) => b.Background = (Brush)FindResource("Card");
            b.MouseLeftButtonUp += (_, e) => { if (!e.Handled) click(); };
        }
        return b;
    }

    static bool IsChannelMode(string id) => id is not ("note" or "task" or "sum" or "remind");
    static readonly SolidColorBrush MineBlue = Frozen(Color.FromRgb(76, 132, 255));
    static readonly Color[] AvatarTones =
    [
        Color.FromRgb(242, 139, 130), Color.FromRgb(251, 188, 4), Color.FromRgb(129, 201, 149), Color.FromRgb(120, 217, 236),
        Color.FromRgb(138, 180, 248), Color.FromRgb(197, 138, 249), Color.FromRgb(255, 139, 203), Color.FromRgb(253, 214, 99),
    ];
    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Color Tone(string name) { int h = 0; foreach (char ch in name) h = h * 31 + char.ToLowerInvariant(ch); return AvatarTones[(h & 0x7fffffff) % AvatarTones.Length]; }
    static string Initial(string name) { foreach (char ch in name) if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString(); return "?"; }
    static SolidColorBrush Wh(byte a) => Frozen(Color.FromArgb(a, 255, 255, 255));

    /// <summary>A clickable rounded piece with a hover tint (the island's own little buttons).</summary>
    static Border Clickable(UIElement child, double radius, Brush rest, Brush hover, Action click, Thickness pad, Thickness margin)
    {
        var b = new Border { Child = child, CornerRadius = new CornerRadius(radius), Background = rest, Padding = pad, Margin = margin, Cursor = Cursors.Hand };
        b.MouseEnter += (_, _) => b.Background = hover;
        b.MouseLeave += (_, _) => b.Background = rest;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    /// <summary>One segment of the modes switch (Note, Task, Sum, Remind).</summary>
    static Border Segment(string label, bool on, Action click)
    {
        var t = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = on ? Frozen(Color.FromRgb(11, 11, 11)) : Wh(0xC0) };
        return Clickable(t, 12, on ? Frozen(Color.FromRgb(245, 245, 247)) : Brushes.Transparent, on ? Frozen(Color.FromRgb(255, 255, 255)) : Wh(0x18), click, new Thickness(11, 4, 11, 4), new Thickness(0));
    }

    /// <summary>A person: a coloured initial avatar and their name; the chosen one sits on a soft pill.</summary>
    static double TextW(string s, double size) =>
        new FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Geist, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, Brushes.White, 1).WidthIncludingTrailingWhitespace * 1.06;

    static Border PersonChip(string name, bool on, Action click, bool showName = true)
    {
        var tone = Tone(name);
        var dot = new Grid { Width = 20, Height = 20, Margin = new Thickness(0, 0, 6, 0) };
        dot.Children.Add(new System.Windows.Shapes.Ellipse { Fill = Frozen(on ? tone : Color.FromArgb(0xC8, tone.R, tone.G, tone.B)) });
        dot.Children.Add(new TextBlock { Text = Initial(name), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Frozen(Color.FromRgb(20, 20, 24)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        if (showName) row.Children.Add(new TextBlock { Text = name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = on ? Frozen(Color.FromRgb(245, 245, 247)) : Wh(0xAA), FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal });
        else dot.Margin = new Thickness(0);
        var chip = Clickable(row, 14, on ? Wh(0x1E) : Brushes.Transparent, on ? Wh(0x26) : Wh(0x10), click, showName ? new Thickness(3, 3, 10, 3) : new Thickness(3), new Thickness(0, 0, 4, 4));
        if (!showName) chip.ToolTip = name;
        return chip;
    }

    /// <summary>A quick reply: outlined, with a reply arrow, so it never looks like a person or a mode.</summary>
    static Border ReplyChip(string text, Action click)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = "\uE97A", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Foreground = Wh(0x96), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) });
        row.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = Wh(0xD8), VerticalAlignment = VerticalAlignment.Center });
        var b = Clickable(row, 12, Brushes.Transparent, Wh(0x1A), click, new Thickness(9, 3, 11, 4), new Thickness(0, 0, 6, 6));
        b.BorderBrush = Wh(0x40); b.BorderThickness = new Thickness(1);
        return b;
    }

    /// <summary>A chat bubble's text: their name in their avatar colour, then the message.</summary>
    static TextBlock BubbleText(string from, string text, bool mine)
    {
        var tb = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White };
        if (!mine) tb.Inlines.Add(new System.Windows.Documents.Run(from + "  ") { Foreground = Frozen(Tone(from)), FontWeight = FontWeights.SemiBold });
        tb.Inlines.Add(new System.Windows.Documents.Run(text));
        return tb;
    }

    Button ChipButton(string text, Action click, bool on = false)
    {
        var btn = new Button { Content = text, Style = (Style)FindResource("Chip"), Tag = on ? "on" : null };
        btn.Click += (_, _) => click();
        return btn;
    }

    static Grid Row(UIElement left, UIElement? right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(left);
        if (right != null) { Grid.SetColumn(right, 1); g.Children.Add(right); if (right is FrameworkElement fe) { fe.VerticalAlignment = VerticalAlignment.Center; fe.Margin = new Thickness(10, 0, 0, 0); } }
        return g;
    }

    static StackPanel Stack(params UIElement[] items) { var s = new StackPanel(); foreach (var i in items) s.Children.Add(i); return s; }

    // --- pages ---

    void BuildToday(IslandView v)
    {
        var body = PageBody.Children;
        var top = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        top.ColumnDefinitions.Add(new ColumnDefinition());
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        top.ColumnDefinitions.Add(new ColumnDefinition());
        var cal = DateWidget();
        var timer = TimerWidget(v);
        Grid.SetColumn(timer, 2);
        top.Children.Add(cal); top.Children.Add(timer);
        body.Add(top);
        // Second row: the weather (or how much of the day is left) and the PC's stats.
        var row2 = new Grid { Margin = new Thickness(0, 0, 0, 7) };
        row2.ColumnDefinitions.Add(new ColumnDefinition());
        row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row2.ColumnDefinitions.Add(new ColumnDefinition());
        var left = WeatherWidget() ?? DayWidget();
        var stats = StatsWidget();
        Grid.SetColumn(stats, 2);
        row2.Children.Add(left); row2.Children.Add(stats);
        body.Add(row2);
        if (v.Update is { } up)
        {
            UIElement? btn = up.Button != null ? ChipButton(up.Button, () => Act(new { type = up.Action }), on: true) : null;
            body.Add(Card(Row(Stack(Small(up.Label), Big(up.Title, 13.5)), btn)));
        }
        if (v.Nudge is { } nd)
        {
            var card = Card(Row(Stack(Big(nd.Title, 13.5), Small(nd.Label)), ChipButton("Got it", () => Act(new { type = "dismiss-nudge" }))));
            card.BorderBrush = (Brush)FindResource("Accent"); card.BorderThickness = new Thickness(1);
            ((TextBlock)((StackPanel)((Grid)card.Child).Children[0]).Children[0]).TextWrapping = TextWrapping.Wrap;
            body.Add(card);
        }
        if (Reminders?.Upcoming is { Count: > 0 } rems)
        {
            body.Add(Label(rems.Count == 1 ? "Reminder" : "Reminders"));
            foreach (var r in rems.Take(4))
            {
                var rr = r;
                body.Add(Card(Row(Stack(Big(r.Text, 13.5), Small(Pcc.Core.Island.PlainReminder.When(r.At, DateTime.Now))), ChipButton("Cancel", () => Reminders.Cancel(rr)))));
            }
        }
        if (v.Class is { } c)
        {
            body.Add(Label(c.Label));
            body.Add(Card(Stack(Big(c.Title), Small(c.Sub)), () => Act(new { type = "open", page = "timetable" })));
        }

        if (v.Presence.Count > 0)
        {
            body.Add(Label(v.PresenceLabel));
            foreach (var p in v.Presence) body.Add(Card(Row(Big(p.Left, 13.5), Small(p.Right))));
        }
        if (v.Countdowns.Count > 0)
        {
            body.Add(Label(v.CountdownsLabel));
            foreach (var cd in v.Countdowns)
                body.Add(Card(Row(Big(cd.Left + (cd.Shared ? "  ♥" : ""), 13.5), Small(cd.Right)), () => Act(new { type = "open", page = "countdowns" })));
        }
        if (v.Workspaces.Count > 0)
        {
            body.Add(Label(v.WorkspacesLabel));
            var wrap = new WrapPanel();
            foreach (var (id, name) in v.Workspaces) wrap.Children.Add(ChipButton(name, () => Act(new { type = "open-workspace", id })));
            body.Add(wrap);
        }
        if (v.Quote != "")
        {
            body.Add(new TextBlock { Text = "“" + v.Quote + "”", FontSize = 13, FontStyle = FontStyles.Italic, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 14, 0, 0) });
            if (v.QuoteAuthor != "") body.Add(new TextBlock { Text = "— " + v.QuoteAuthor, FontSize = 11.5, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(2, 3, 0, 0) });
        }
    }

    // The date: big day number, weekday and month, the week number, and this week's days (today lit).
    Border DateWidget()
    {
        var now = DateTime.Now;
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new TextBlock { Text = now.Day.ToString(), FontSize = 30, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
        var wd = new StackPanel { Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        wd.Children.Add(new TextBlock { Text = now.ToString("ddd").ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeights.Bold });
        wd.Children.Add(new TextBlock { Text = now.ToString("MMM").ToUpperInvariant(), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Dim") });
        head.Children.Add(wd);
        int week = System.Globalization.ISOWeek.GetWeekOfYear(now);
        var wk = new TextBlock { Text = $"Week {week}", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        g.Children.Add(head); g.Children.Add(wk);
        var days = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new Thickness(0, 6, 0, 0) };
        int back = ((int)now.DayOfWeek + 6) % 7;   // the week starts on Monday
        for (int i = 0; i < 7; i++)
        {
            var d = now.Date.AddDays(i - back);
            bool today = d == now.Date;
            var cell = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            cell.Children.Add(new TextBlock { Text = d.ToString("ddd")[..1], FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = today ? Brushes.White : (Brush)FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Center });
            cell.Children.Add(new TextBlock { Text = d.Day.ToString(), FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = today ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xC7, 0xC7, 0xCC)), HorizontalAlignment = HorizontalAlignment.Center });
            days.Children.Add(today ? new Border { Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C)), CornerRadius = new CornerRadius(7), Padding = new Thickness(3, 1, 3, 2), HorizontalAlignment = HorizontalAlignment.Center, Child = cell } : cell);
        }
        Grid.SetRow(days, 1);
        g.Children.Add(days);
        var b = Card(g, () => Act(new { type = "open", page = "timetable" }));
        b.Margin = new Thickness(0); b.Padding = new Thickness(13, 9, 13, 9);
        return b;
    }

    // ===== Small widgets =====

    string WeatherJson() => _hasState && _state.TryGetProperty("weather", out var w) && w.ValueKind == System.Text.Json.JsonValueKind.Object ? w.GetRawText() : "";

    // The weather for the city in PCC's Settings (the dashboard fetches it from Open-Meteo).
    Border? WeatherWidget()
    {
        if (!_hasState || !_state.TryGetProperty("weather", out var w) || w.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
        double temp = w.TryGetProperty("temp", out var t) && t.TryGetDouble(out var tv) ? tv : double.NaN;
        if (double.IsNaN(temp)) return null;
        int code = w.TryGetProperty("code", out var c) && c.TryGetInt32(out var cv) ? cv : 0;
        bool day = !w.TryGetProperty("day", out var d) || d.ValueKind != System.Text.Json.JsonValueKind.False;
        string text = w.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "";
        string city = w.TryGetProperty("city", out var ct) ? ct.GetString() ?? "" : "";
        string icon = code switch
        {
            0 => day ? "Sun" : "Moon",
            <= 2 => day ? "CloudSun" : "Cloud",
            3 => "Cloud",
            <= 48 => "CloudFog",
            <= 57 => "CloudDrizzle",
            <= 67 or (>= 80 and <= 82) => "CloudRain",
            <= 77 => "Snowflake",
            _ => "CloudLightning",
        };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new Icon { Kind = icon, Size = 22, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(new TextBlock { Text = $"{Math.Round(temp)}°", FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var s = new StackPanel();
        s.Children.Add(head);
        s.Children.Add(new TextBlock { Text = text == "" ? city : char.ToUpper(text[0]) + text[1..] + (city != "" ? " · " + city : ""), FontSize = 11.5, Foreground = (Brush)FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) });
        var b = Card(s, () => Act(new { type = "open", page = "life" }));
        b.Margin = new Thickness(0); b.Padding = new Thickness(13, 9, 13, 9);
        return b;
    }

    // How much of the day has gone (shown when no weather city is set).
    Border DayWidget()
    {
        var now = DateTime.Now;
        double gone = now.TimeOfDay.TotalHours / 24;
        var left = now.Date.AddDays(1) - now;
        var s = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new Icon { Kind = now.Hour is >= 6 and < 18 ? "Sun" : "Moon", Size = 18, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(new TextBlock { Text = $"{(int)Math.Round(gone * 100)}%", FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        s.Children.Add(head);
        s.Children.Add(Bar(gone, (Brush)FindResource("Accent"), 6));
        s.Children.Add(new TextBlock { Text = IslandModel.Say(SimpleVoice, now, $"{(int)left.TotalHours}h {left.Minutes}m left today", $"{(int)left.TotalHours}h {left.Minutes}m of today left. Use them well", $"{(int)left.TotalHours}h {left.Minutes}m left, no pressure (some pressure)"), FontSize = 11.5, Foreground = (Brush)FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis });
        var b = Card(s);
        b.Margin = new Thickness(0); b.Padding = new Thickness(13, 9, 13, 9);
        return b;
    }

    static string StatsKey() { var st = SystemStats.Now(); return $"{st.Cpu / 5}|{st.Memory}|{st.Battery}|{st.Charging}"; }

    // CPU, memory and battery as three small bars.
    Border StatsWidget()
    {
        var st = SystemStats.Now();
        var s = new StackPanel();
        void Line(string icon, string name, int pc, string right)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.Children.Add(new Icon { Kind = icon, Size = 12, Foreground = (Brush)FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center });
            var n = new TextBlock { Text = name, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Dim"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(n, 1); g.Children.Add(n);
            var bar = Bar(pc / 100.0, pc >= 85 ? new SolidColorBrush(Tones.Orange) : Brushes.White, 0);
            bar.VerticalAlignment = VerticalAlignment.Center;
            bar.Margin = new Thickness(2, 0, 6, 0);
            Grid.SetColumn(bar, 2); g.Children.Add(bar);
            var r = new TextBlock { Text = right, FontSize = 11, FontFamily = (FontFamily)FindResource("Mono"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(r, 3); g.Children.Add(r);
            s.Children.Add(g);
        }
        Line("Cpu", "CPU", st.Cpu, $"{st.Cpu}%");
        Line("MemoryStick", "RAM", st.Memory, $"{st.Memory}%");
        if (st.Battery is int bat) Line(st.Charging ? "BatteryCharging" : "Battery", "BAT", bat, $"{bat}%");
        var b = Card(s, () => Act(new { type = "open", page = "launch" }));
        b.Margin = new Thickness(0); b.Padding = new Thickness(12, 10, 12, 7);
        return b;
    }

    // A thin rounded progress bar.
    static Grid Bar(double value, Brush fill, double bottom)
    {
        var g = new Grid { Height = 4, Margin = new Thickness(0, 6, 4, bottom) };
        g.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(2) });
        var f = new Border { Background = fill, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
        g.SizeChanged += (_, _) => f.Width = Math.Max(4, g.ActualWidth * Math.Clamp(value, 0, 1));
        g.Children.Add(f);
        return g;
    }

    // The focus timer: a ring with the time in it, its name, and play / reset.
    Border TimerWidget(IslandView v)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var ring = new Grid { Width = 54, Height = 54, VerticalAlignment = VerticalAlignment.Center };
        ring.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C)), StrokeThickness = 4 });
        if (v.TimerRunning) ring.Children.Add(new System.Windows.Shapes.Ellipse { Stroke = new SolidColorBrush(Tones.Orange), StrokeThickness = 4, Opacity = 0.9 });
        ring.Children.Add(new TextBlock { Text = v.TimerTime, FontSize = 12, FontWeight = FontWeights.Bold, FontFamily = (FontFamily)FindResource("Mono"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        g.Children.Add(ring);
        var right = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(new TextBlock { Text = v.TimerLabel != "" ? v.TimerLabel : "Focus timer", FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        right.Children.Add(new TextBlock { Text = v.TimerRunning ? "Running" : "Ready when you are", FontSize = 11.5, Foreground = (Brush)FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 6) });
        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        btns.Children.Add(RoundButton(v.TimerRunning ? "Pause" : "Play", true, v.TimerButton, () => Act(new { type = "pomo-toggle" })));
        btns.Children.Add(RoundButton("RotateCcw", false, "Reset", () => Act(new { type = "pomo-reset" })));
        right.Children.Add(btns);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        var b = Card(g);
        b.Margin = new Thickness(0); b.Padding = new Thickness(11, 9, 11, 9);
        return b;
    }

    Button RoundButton(string icon, bool primary, string tip, Action click)
    {
        var ic = new Icon { Kind = icon, Size = 13, Foreground = primary ? new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)) : Brushes.White };
        if (primary && icon is "Play" or "Pause") ic.Fill = ic.Foreground;
        var bd = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = primary ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C)), Child = ic };
        var btn = new Button { Style = (Style)FindResource("Flat"), Content = bd, ToolTip = tip, Margin = new Thickness(0, 0, 6, 0) };
        btn.Click += (_, _) => click();
        return btn;
    }

    // Shelf and Clipboard (filled in by IslandShelf.cs when those are on).
    string ExtraPageKey() => ExtraKey?.Invoke(_lastTab) ?? "";
    public Func<string, string>? ExtraKey { get; set; }
    public Action<string, UIElementCollection>? ExtraBuild { get; set; }

    void BuildExtraPage(string tab)
    {
        if (ExtraBuild != null) { ExtraBuild(tab, PageBody.Children); return; }
        Empty(tab == "shelf" ? "Folder" : "Clipboard", tab == "shelf" ? "Shelf" : "Clipboard", "Coming soon. Patience, legend.");
    }

    /// <summary>The empty-page look: a soft icon, a title and a line under it, centred.</summary>
    public void Empty(string icon, string title, string line)
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 34, 0, 0) };
        s.Children.Add(new Icon { Kind = icon, Size = 22, Foreground = (Brush)FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Center });
        s.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) });
        s.Children.Add(new TextBlock { Text = line, FontSize = 11.5, Foreground = (Brush)FindResource("Dim"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        PageBody.Children.Add(s);
    }

    void BuildMessages(IslandView v)
    {
        var body = PageBody.Children;
        if (v.Messages.Count == 0)
        {
            Empty("MessageCircle", "Nothing yet", IslandModel.Say(SimpleVoice, DateTime.Now, "No new messages", "No new messages. Nobody loves you (jk)", "Inbox zero, flex"));
            return;
        }
        body.Add(Label(v.MessagesLabel));
        foreach (var m in v.Messages)
        {
            var head = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis };
            head.Inlines.Add(new System.Windows.Documents.Run(m.From) { FontWeight = FontWeights.SemiBold });
            head.Inlines.Add(new System.Windows.Documents.Run(m.Head) { Foreground = (Brush)FindResource("Dim") });
            var text = new TextBlock { Text = m.Text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0), MaxHeight = 54, TextTrimming = TextTrimming.CharacterEllipsis };
            var x = new Button { Style = (Style)FindResource("Flat"), Padding = new Thickness(6), ToolTip = "Mark as read", Content = new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 10, Foreground = (Brush)FindResource("Dim") } };
            string id = m.Id, channelId = m.ChannelId;
            x.Click += (_, e) => { e.Handled = true; Act(new { type = "message-read", id }); };
            var row = Row(Stack(head, text), x);
            ((FrameworkElement)row.Children[1]).VerticalAlignment = VerticalAlignment.Top;
            body.Add(Card(row, () => { if (channelId != "") StartReply(channelId); }));
        }
        if (v.MessagesMore != "") body.Add(new TextBlock { Text = v.MessagesMore, FontSize = 12, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(2, 4, 0, 0) });
    }

    void BuildMail(IslandView v)
    {
        var body = PageBody.Children;
        if (v.Mail is { } mail)
        {
            body.Add(Label(mail.Label));
            body.Add(Card(Stack(Big(mail.Title, 13.5), Small(mail.From)), () => { Act(new { type = "open", page = "inbox" }); OpenPccRequested?.Invoke(); }));
        }
        else body.Add(new TextBlock { Text = IslandModel.Say(SimpleVoice, DateTime.Now, "No important emails", "No important emails. Adulting can wait", "Inbox chill, nothing important"), Foreground = (Brush)FindResource("Dim"), FontSize = 13, Margin = new Thickness(2, 14, 0, 0) });
        var open = ChipButton("Inbox", () => { Act(new { type = "open", page = "inbox" }); OpenPccRequested?.Invoke(); });
        open.Margin = new Thickness(0, 8, 0, 0); open.HorizontalAlignment = HorizontalAlignment.Left;
        body.Add(open);
    }

    bool SimpleVoice => !_hasState || (_state.TryGetProperty("keepSimple", out var k) && k.ValueKind == System.Text.Json.JsonValueKind.True);

    // ===== The text box =====

    string _composeKey = "";

    void RenderCompose(bool here)
    {
        var v = _view;
        // Today: notes, tasks and channels; Messages: channels only.
        var modes = _lastTab == "messages" ? v.Modes.Where(m => m.Id is not ("note" or "task")).ToList()
            : v.Modes.Where(m => m.Id is "note" or "task").Concat(v.Capture ? Tools : []).Concat(v.Modes.Where(m => m.Id is not ("note" or "task"))).ToList();
        if (!here || modes.Count == 0)
        {
            ComposeBar.Visibility = Visibility.Collapsed;
            if (_chatMode) { _chatMode = false; ChatFade(PageScroll, 1, 1); ComposeBar.Margin = new Thickness(14, 6, 14, 14); }
            return;
        }
        ComposeBar.Visibility = Visibility.Visible;
        if (!modes.Any(m => m.Id == _composeMode)) _composeMode = modes[0].Id;
        var mode = modes.First(m => m.Id == _composeMode);
        ComposeHint.Text = ComposeInput.Text == "" ? (_sentNote != "" ? _sentNote : mode.Placeholder) : "";
        ComposeSend.Content = mode.Id == "sum" ? SumButton() : mode.Button;

        string key = _lastTab + string.Join(",", modes.Select(m => m.Id + m.Label)) + "|" + _composeMode + "|" + string.Join("\n", v.Thread.Select(t => t.ToString())) + string.Join(",", v.NudgeChips);
        if (key == _composeKey) return;
        _composeKey = key;
        ComposeModes.Children.Clear();
        if (modes.Count > 1)
        {
            // Four looks for four things: modes = one segmented switch, people = initial avatars,
            // quick replies = outlined chips with a reply arrow, your messages = blue bubbles.
            void Pick(string id) { _composeMode = id; _composeKey = ""; RenderCompose(true); }
            var tools = modes.Where(m => !IsChannelMode(m.Id)).ToList();
            var people = modes.Where(m => IsChannelMode(m.Id)).ToList();
            if (tools.Count > 0)
            {
                var seg = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var m in tools) { string id = m.Id; seg.Children.Add(Segment(m.Label, id == _composeMode, () => Pick(id))); }
                ComposeModes.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)), CornerRadius = new CornerRadius(14), Padding = new Thickness(2), Margin = new Thickness(0, 0, 8, 4), Child = seg });
                if (people.Count > 0) ComposeModes.Children.Add(new Border { Width = 1, Height = 18, Background = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)), Margin = new Thickness(0, 5, 8, 9), VerticalAlignment = VerticalAlignment.Top });
            }
            // One row: names when they all fit, else avatars with the chosen one's name, and "+N" for the rest.
            double avail = (ComposeBar.ActualWidth > 0 ? ComposeBar.ActualWidth : 372) - 12;
            double used = tools.Count == 0 ? 0 : tools.Sum(m => TextW(m.Label, 12) + 22) + 4 + 8 + (people.Count > 0 ? 9 : 0);
            double ChipW(ComposeMode m, bool name) => 3 + 20 + (name ? 6 + TextW(m.Label, 12) + 10 : 3) + 4;
            bool names = used + people.Sum(m => ChipW(m, true)) <= avail;
            var shown = people.ToList();
            while (shown.Count > 1 && used + shown.Sum(m => ChipW(m, names || m.Id == _composeMode)) + (shown.Count < people.Count ? 28 : 0) > avail)
            {
                int drop = shown.FindLastIndex(m => m.Id != _composeMode);
                if (drop < 0) break;
                shown.RemoveAt(drop);
            }
            foreach (var m in shown) { string id = m.Id; ComposeModes.Children.Add(PersonChip(m.Label, id == _composeMode, () => Pick(id), names || id == _composeMode)); }
            if (shown.Count < people.Count)
            {
                int at = Math.Max(0, people.FindIndex(m => m.Id == _composeMode));
                var next = Enumerable.Range(1, people.Count).Select(k => people[(at + k) % people.Count]).First(m => !shown.Contains(m));
                var more = new TextBlock { Text = "+" + (people.Count - shown.Count), FontSize = 11, Foreground = Wh(0xD2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var plus = Clickable(more, 12, Wh(0x1A), Wh(0x2E), () => Pick(next.Id), new Thickness(0), new Thickness(0, 0, 0, 4));
                plus.Width = 24; plus.Height = 24; plus.ToolTip = string.Join(", ", people.Where(m => !shown.Contains(m)).Select(m => m.Label));
                ComposeModes.Children.Add(plus);
            }
        }
        ComposeThread.Children.Clear();
        ComposeNudges.Children.Clear();
        bool channel = _composeMode is not ("note" or "task" or "sum" or "remind");
        // Chat mode: replying to someone, the page steps aside and the island grows to fit the chat.
        bool chat = channel && _composing && _lastTab is "today" or "messages";
        if (chat != _chatMode)
        {
            _chatMode = chat;
            _chatEnter = chat;
            ChatFade(PageScroll, chat ? 0 : 1, chat ? 160 : 220);
            ComposeBar.Margin = new Thickness(14, chat ? 2 : 6, 14, 14);
        }
        if (channel && _composing)
        {
            foreach (var t in v.Thread.TakeLast(3))
            {
                var bubble = new Border
                {
                    Background = t.Mine ? MineBlue : (Brush)FindResource("Card"),
                    CornerRadius = new CornerRadius(12), Padding = new Thickness(11, 6, 11, 7), Margin = new Thickness(0, 0, 0, 6), MaxWidth = 290,
                    HorizontalAlignment = t.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    Child = BubbleText(t.From, t.Text, t.Mine),
                };
                ComposeThread.Children.Add(bubble);
            }
            foreach (var n in v.NudgeChips)
            {
                string text = n, ch = _composeMode;
                ComposeNudges.Children.Add(ReplyChip(text, () => { Act(new { type = "send-message", channelId = ch, text, kind = "nudge" }); Sent(ch); }));
            }
        }
        if (_chatEnter && chat)
        {
            // The chat opening: bubbles rise in one after another, then the quick replies.
            _chatEnter = false;
            int k = 0;
            foreach (FrameworkElement el in ComposeThread.Children) Rise(el, 40 + 45 * k++);
            k = 0;
            foreach (FrameworkElement el in ComposeNudges.Children) Rise(el, 150 + 25 * k++, 6);
        }
        if (_mode == Mode.Open) SetShapeSize(OpenSize(), true);
    }

    bool _chatMode, _chatEnter;

    /// <summary>Fades in and slides up from a little below (the chat opening).</summary>
    static void Rise(FrameworkElement el, int delayMs, double from = 10)
    {
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var t = new TranslateTransform(0, from);
        el.RenderTransform = t;
        el.Opacity = 0;
        var begin = TimeSpan.FromMilliseconds(delayMs);
        el.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { BeginTime = begin, EasingFunction = ease });
        t.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(260)) { BeginTime = begin, EasingFunction = ease });
    }

    static void ChatFade(UIElement el, double to, int ms)
    {
        el.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
        el.IsHitTestVisible = to > 0.5;
    }

    void StartReply(string channelId)
    {
        _composeMode = channelId;
        _composeKey = "";
        if (_lastTab != "messages" && _lastTab != "today") SelectTab("messages");
        BeginComposing();
    }

    void Compose_MouseDown(object sender, MouseButtonEventArgs e) => BeginComposing();

    // The island normally refuses the keyboard so it never interrupts typing elsewhere; it asks for it only while you write.
    void BeginComposing()
    {
        if (_composing) { ComposeInput.Focus(); return; }
        _composing = true;
        _pinned = true;
        Native.SetExStyle(_hwnd, 0, Native.WS_EX_NOACTIVATE);
        Activate();
        ComposeInput.Focus();
        Keyboard.Focus(ComposeInput);
        _composeKey = "";
        RenderCompose(true);
    }

    void StopComposing()
    {
        if (!_composing) return;
        _composing = false;
        _pinned = false;
        Native.SetExStyle(_hwnd, Native.WS_EX_NOACTIVATE, 0);
        _composeKey = "";
        RenderCompose(_lastTab is "today" or "messages");
    }

    void Compose_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; Send(); }
        else if (e.Key == Key.Escape) { e.Handled = true; ComposeInput.Text = ""; StopComposing(); }
        else Dispatcher.BeginInvoke(new Action(() => ComposeHint.Text = ComposeInput.Text == "" ? ComposeHint.Text : ""), DispatcherPriority.Input);
    }

    void ComposeSend_Click(object sender, RoutedEventArgs e) => Send();

    void Send()
    {
        string text = ComposeInput.Text.Trim();
        if (text == "") return;
        string mode = _composeMode;
        if (mode == "sum") { SendSum(text); return; }
        if (mode == "remind") { SendReminder(text); return; }
        if (mode == "note") Act(new { type = "quick-note", text });
        else if (mode == "task") Act(new { type = "quick-task", text });
        else Act(new { type = "send-message", channelId = mode, text });
        ComposeInput.Text = "";
        Sent(mode);
    }

    // ===== Sum and Remind (the island's own tools in the box) =====

    public IslandReminders? Reminders { get; set; }

    static readonly Pcc.Core.Island.ComposeMode[] Tools =
    [
        new("sum", "Sum", "18% of 2400, 100 usd to inr…", "="),
        new("remind", "Remind", "Call Andy in 20 min, gym at 7pm…", "Set"),
    ];

    string _sumAnswer = "";
    string _rateFor = "";

    void Compose_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_composeMode != "sum") return;
        ComposeSend.Content = SumButton();
    }

    /// <summary>The answer so far, shown on the button ("= 432"); a currency sum asks for today's rate.</summary>
    string SumButton()
    {
        string text = ComposeInput.Text.Trim();
        _sumAnswer = "";
        if (Pcc.Core.Island.QuickMath.Eval(text) is double v) _sumAnswer = Pcc.Core.Island.QuickMath.Format(v);
        else if (Pcc.Core.Island.QuickMath.Currency(text) is { } c)
        {
            if (Rates.Cached(c.From, c.To) is double rate) _sumAnswer = Pcc.Core.Island.QuickMath.Format(Math.Round(c.Amount * rate, 2)) + " " + c.To;
            else if (_rateFor != c.From + c.To)
            {
                _rateFor = c.From + c.To;
                _ = Rates.Get(c.From, c.To).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() => { _rateFor = ""; if (_composeMode == "sum") ComposeSend.Content = SumButton(); })));
            }
        }
        return _sumAnswer == "" ? "=" : "= " + _sumAnswer;
    }

    void SendSum(string text)
    {
        SumButton();
        if (_sumAnswer == "") { ShowSent(Pcc.Core.Island.QuickMath.Currency(text) != null ? "Couldn't get today's rate" : "That doesn't add up. Try 18% of 2400"); return; }
        string number = _sumAnswer.Split(' ')[0].Replace(",", "");
        try { Clipboard.SetText(number); } catch { }
        ComposeInput.Text = "";
        ShowSent($"{_sumAnswer}, copied");
        StopComposing();
    }

    void SendReminder(string text)
    {
        var r = Reminders?.Add(text);
        if (r == null) { ShowSent("Add a time, like “in 20 min” or “at 6pm”"); return; }
        ComposeInput.Text = "";
        ShowSent("Reminder set " + Pcc.Core.Island.PlainReminder.When(r.At, DateTime.Now));
        StopComposing();
    }

    void ShowSent(string note)
    {
        _sentNote = note;
        _composeKey = "";
        _sentTimer?.Stop();
        _sentTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
        _sentTimer.Tick += (_, _) => { _sentTimer!.Stop(); _sentNote = ""; Refresh(); };
        _sentTimer.Start();
        Refresh();
    }

    // "Saved to Notes" / "Sent" in the box for a moment.
    void Sent(string mode)
    {
        _sentNote = IslandModel.SentNote(SimpleVoice, DateTime.Now, mode);
        if (mode is "note" or "task") StopComposing();
        _sentTimer?.Stop();
        _sentTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _sentTimer.Tick += (_, _) => { _sentTimer!.Stop(); _sentNote = ""; Refresh(); };
        _sentTimer.Start();
        Refresh();
    }
}
