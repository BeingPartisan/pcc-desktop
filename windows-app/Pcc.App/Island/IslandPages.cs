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
        if (_lastTab is not ("today" or "messages" or "mail" or "shelf" or "clipboard")) return;
        // Rebuild only when the text changes.
        var v = _view;
        string key = _lastTab + "|" + System.Text.Json.JsonSerializer.Serialize(new
        {
            u = v.Update?.ToString(), n = v.Nudge?.ToString(), v.MessagesLabel, m = v.Messages.Select(x => x.ToString()), v.MessagesMore,
            p = v.Presence.Select(x => x.ToString()), c = v.Countdowns.Select(x => x.ToString()), v.TimerLabel, v.TimerTime, v.TimerButton,
            k = v.Class?.ToString(), ma = v.Mail?.ToString(), w = v.Workspaces.Select(x => x.Id + x.Name), v.Quote,
            d = DateTime.Now.ToString("yyyyMMdd"), x = ExtraPageKey(),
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
        var modes = _lastTab == "messages" ? v.Modes.Where(m => m.Id is not ("note" or "task")).ToList() : v.Modes;
        if (!here || modes.Count == 0) { ComposeBar.Visibility = Visibility.Collapsed; return; }
        ComposeBar.Visibility = Visibility.Visible;
        if (!modes.Any(m => m.Id == _composeMode)) _composeMode = modes[0].Id;
        var mode = modes.First(m => m.Id == _composeMode);
        ComposeHint.Text = ComposeInput.Text == "" ? (_sentNote != "" ? _sentNote : mode.Placeholder) : "";
        ComposeSend.Content = mode.Button;

        string key = _lastTab + string.Join(",", modes.Select(m => m.Id + m.Label)) + "|" + _composeMode + "|" + string.Join("\n", v.Thread.Select(t => t.ToString())) + string.Join(",", v.NudgeChips);
        if (key == _composeKey) return;
        _composeKey = key;
        ComposeModes.Children.Clear();
        if (modes.Count > 1)
            foreach (var m in modes)
            {
                string id = m.Id;
                ComposeModes.Children.Add(ChipButton(m.Label, () => { _composeMode = id; _composeKey = ""; RenderCompose(true); }, on: id == _composeMode));
            }
        ComposeThread.Children.Clear();
        ComposeNudges.Children.Clear();
        bool channel = _composeMode is not ("note" or "task");
        if (channel && _composing)
        {
            foreach (var t in v.Thread.TakeLast(3))
            {
                var bubble = new Border
                {
                    Background = t.Mine ? (Brush)FindResource("Accent") : (Brush)FindResource("Card"),
                    CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 0, 4), MaxWidth = 300,
                    HorizontalAlignment = t.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    Child = new TextBlock { Text = (t.Mine ? "" : t.From + ": ") + t.Text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = t.Mine ? (Brush)FindResource("AccentInk") : Brushes.White },
                };
                ComposeThread.Children.Add(bubble);
            }
            foreach (var n in v.NudgeChips)
            {
                string text = n, ch = _composeMode;
                ComposeNudges.Children.Add(ChipButton(text, () => { Act(new { type = "send-message", channelId = ch, text, kind = "nudge" }); Sent(ch); }));
            }
        }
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
        if (mode == "note") Act(new { type = "quick-note", text });
        else if (mode == "task") Act(new { type = "quick-task", text });
        else Act(new { type = "send-message", channelId = mode, text });
        ComposeInput.Text = "";
        Sent(mode);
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
