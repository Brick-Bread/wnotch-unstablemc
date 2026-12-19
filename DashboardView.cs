using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace UnstableMcNotch;

/// <summary>
/// The UnstableMC tab and widget, drawn in the server's own colours: a hero with the logo, the
/// player count and the last 24 hours as a graph, tiles for KOTH, the restart, today and the sale,
/// and columns for news, leaderboards and the store. Built once; <see cref="Apply"/> refreshes it.
/// Every method runs on the UI thread.
/// </summary>
internal sealed class DashboardView
{
    // Store brand tokens (player-copy skill), used as flat colours.
    public static readonly Color Bg = Rgb(0x0E, 0x0A, 0x16);
    public static readonly Color Surface = Rgb(0x1A, 0x13, 0x26);
    public static readonly Color Surface2 = Rgb(0x2A, 0x20, 0x40);
    public static readonly Color Primary = Rgb(0xE0, 0x20, 0xF0);
    public static readonly Color Secondary = Rgb(0x7C, 0x3A, 0xED);
    public static readonly Color Muted = Rgb(0xB7, 0xAE, 0xCB);
    public static readonly Color OnlineGreen = Rgb(0x4A, 0xDE, 0x80);
    public static readonly Color Text = Rgb(0xF6, 0xF1, 0xFF);
    public static readonly Color Red = Rgb(0xF8, 0x71, 0x71);
    public static readonly Color Amber = Rgb(0xFB, 0xBF, 0x24);

    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Images = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    private readonly DashActions _actions;
    private readonly bool _compact;
    private readonly Border _root;
    private DashboardModel? _model;
    private string? _board;

    public DashboardView(DashActions actions, bool compact)
    {
        _actions = actions;
        _compact = compact;
        _root = new Border
        {
            Background = new SolidColorBrush(Bg),
            CornerRadius = new CornerRadius(compact ? 12 : 14),
            Padding = new Thickness(compact ? 12 : 18),
            ClipToBounds = true,
            SnapsToDevicePixels = true,
        };
        _root.SetResourceReference(TextElement.FontFamilyProperty, "UiFontFamily");
        _root.Child = Muted_("Loading…", 13);
    }

    public FrameworkElement Element => _root;

    public void Apply(DashboardModel model)
    {
        _model = model;
        _board ??= model.Boards.FirstOrDefault()?.Name;
        _root.Child = _compact ? BuildCompact(model) : BuildFull(model);
    }

    // ---- The tab ------------------------------------------------------------------------------

    private UIElement BuildFull(DashboardModel m)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        grid.Children.Add(Hero(m));
        UIElement tiles = Tiles(m);
        Grid.SetRow(tiles, 1);
        grid.Children.Add(tiles);
        if (m.Owner.Count > 0)
        {
            UIElement owner = OwnerRow(m.Owner);
            Grid.SetRow(owner, 2);
            grid.Children.Add(owner);
        }

        var columns = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < 3; i++)
        {
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? 1.15 : 1, GridUnitType.Star) });
        }

        AddColumn(columns, 0, "News", NewsList(m), "All posts", () => _actions.OpenUrl(Fallback.Site + "/news"));
        AddColumn(columns, 1, "Leaderboards", Leaderboard(m), "All", () => _actions.OpenUrl(Fallback.Site + "/leaderboards"));
        if (m.Store is { } store)
        {
            AddColumn(columns, 2, "Store", StorePanel(store), "Test alert", _actions.TestAlert);
        }
        else
        {
            AddColumn(columns, 2, "Servers", ServersPanel(m), "Status", () => _actions.OpenUrl(Fallback.Site + "/status"));
        }

        Grid.SetRow(columns, 3);
        grid.Children.Add(columns);
        return grid;
    }

    private static UIElement OwnerRow(IReadOnlyList<DashTile> tiles)
    {
        var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < tiles.Count; i++)
        {
            DashTile t = tiles[i];
            Color value = t.Tone switch { "good" => OnlineGreen, "warn" => Amber, "bad" => Red, _ => Text };
            FrameworkElement tile = Tile(t.Label, t.Value, t.Detail, Surface, value);
            tile.Margin = new Thickness(i == 0 ? 0 : 6, 0, i == tiles.Count - 1 ? 0 : 6, 0);
            tile.ToolTip = t.Detail;
            row.Children.Add(tile);
        }

        return row;
    }

    private UIElement Hero(DashboardModel m)
    {
        var hero = new Grid { Height = m.Owner.Count > 0 ? 136 : 150 };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new StackPanel();
        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(Picture(Fallback.Site + "/favicon-180.png", 28, null, radius: 6));
        var name = Label("UnstableMC", 20, Text, FontWeights.Bold);
        name.Margin = new Thickness(10, 0, 0, 0);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFontFamily");
        title.Children.Add(name);
        left.Children.Add(title);

        var status = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        Color dot = m.Online switch { true => OnlineGreen, false => Red, _ => Muted };
        status.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = new SolidColorBrush(dot), VerticalAlignment = VerticalAlignment.Center });
        var address = Label(m.Online == false ? "Down" : m.Java, 12.5, Muted);
        address.Margin = new Thickness(7, 0, 8, 0);
        status.Children.Add(address);
        status.Children.Add(Chip("Copy IP", Surface2, Text, () => _actions.Copy(m.Java)));
        left.Children.Add(status);

        var count = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        var big = Label(m.Online == false ? "0" : m.Players.ToString("N0"), 48, Text, FontWeights.Bold);
        big.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFontFamily");
        count.Children.Add(big);
        var sub = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 6, 0, 0) };
        sub.Children.Add(Label("online now", 13, Text));
        sub.Children.Add(Label($"peak {m.Peak24h} in 24 h", 12, Muted));
        count.Children.Add(sub);
        left.Children.Add(count);

        if (m.OnlineNow.Count > 0)
        {
            var heads = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            foreach (DashHead h in m.OnlineNow.Take(12))
            {
                FrameworkElement face = Picture(h.Head, 18, h.Name, radius: 3);
                face.Margin = new Thickness(0, 0, 3, 0);
                face.ToolTip = h.Name;
                heads.Children.Add(face);
            }

            if (m.OnlineNow.Count > 12)
            {
                var more = Label($"+{m.OnlineNow.Count - 12}", 11.5, Muted);
                more.VerticalAlignment = VerticalAlignment.Center;
                more.Margin = new Thickness(3, 0, 0, 0);
                heads.Children.Add(more);
            }

            left.Children.Add(heads);
        }

        hero.Children.Add(left);

        var chart = new Border
        {
            Background = new SolidColorBrush(Surface),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 8),
        };
        var chartGrid = new Grid();
        chartGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        chartGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        chartGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new DockPanel();
        var caption = Label("Players, last 24 hours", 12, Muted);
        DockPanel.SetDock(caption, Dock.Left);
        head.Children.Add(caption);
        var services = ServiceDots(m);
        services.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(services);
        chartGrid.Children.Add(head);
        var graph = new Sparkline(m.Series, Primary) { Margin = new Thickness(0, 6, 0, 4) };
        Grid.SetRow(graph, 1);
        chartGrid.Children.Add(graph);
        var axis = new DockPanel();
        var from = Label("24 h ago", 10.5, Muted);
        DockPanel.SetDock(from, Dock.Left);
        axis.Children.Add(from);
        var to = Label("now", 10.5, Muted);
        to.HorizontalAlignment = HorizontalAlignment.Right;
        axis.Children.Add(to);
        Grid.SetRow(axis, 2);
        chartGrid.Children.Add(axis);
        chart.Child = chartGrid;
        Grid.SetColumn(chart, 1);
        hero.Children.Add(chart);
        return hero;
    }

    private UIElement Tiles(DashboardModel m)
    {
        var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 12, 0, 0) };
        row.Children.Add(Tile("Next KOTH", m.KothIn, $"at {m.KothAt}, /warp koth", Surface, Text));
        row.Children.Add(Tile("Daily restart", m.RestartIn, $"at {m.RestartAt}", Surface, Text));
        row.Children.Add(Tile("Today", $"{m.TodayPlayers:N0} played", $"{m.NewToday:N0} new · {m.TotalPlayers:N0} all time", Surface, Text));
        if (m.Sale is { } sale)
        {
            FrameworkElement tile = Tile(sale.Name, $"{sale.Percent}% off", m.SaleLeft is null ? "store" : $"{m.SaleLeft} left", Primary, Colors.White, muted: Rgb(0xFB, 0xE4, 0xFF));
            Clickable(tile, () => _actions.OpenUrl(sale.Url ?? Fallback.Store));
            row.Children.Add(tile);
        }
        else
        {
            FrameworkElement tile = Tile("Bedrock", m.Bedrock.Split(':')[0], "port " + (m.Bedrock.Split(':').ElementAtOrDefault(1) ?? "19132"), Surface, Text);
            Clickable(tile, () => _actions.Copy(m.Bedrock));
            row.Children.Add(tile);
        }

        for (int i = 0; i < row.Children.Count; i++)
        {
            ((FrameworkElement)row.Children[i]).Margin = new Thickness(i == 0 ? 0 : 6, 0, i == row.Children.Count - 1 ? 0 : 6, 0);
        }

        return row;
    }

    private UIElement NewsList(DashboardModel m)
    {
        var list = new StackPanel();
        if (m.Problem is not null)
        {
            list.Children.Add(Label(m.Problem, 12, Amber, wrap: true));
        }

        foreach (DashNews n in m.News.Take(4))
        {
            var item = new StackPanel { Margin = new Thickness(0, 0, 0, 9), Background = Brushes.Transparent };
            var top = new DockPanel();
            var ago = Label(n.Ago, 11, Muted);
            DockPanel.SetDock(ago, Dock.Right);
            top.Children.Add(ago);
            top.Children.Add(Label(n.Title, 13, Text, FontWeights.SemiBold, trim: true));
            item.Children.Add(top);
            if (!string.IsNullOrWhiteSpace(n.Preview))
            {
                var preview = Label(n.Preview!, 11.5, Muted, wrap: true);
                preview.MaxHeight = 32;
                item.Children.Add(preview);
            }

            Clickable(item, () => _actions.OpenUrl(n.Url));
            list.Children.Add(item);
        }

        return list;
    }

    private UIElement Leaderboard(DashboardModel m)
    {
        var panel = new StackPanel();
        var tabs = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (DashBoard b in m.Boards)
        {
            bool on = b.Name == _board;
            tabs.Children.Add(Chip(b.Name, on ? Primary : Surface2, on ? Colors.White : Muted, () =>
            {
                _board = b.Name;
                if (_model is not null)
                {
                    Apply(_model);
                }
            }, margin: new Thickness(0, 0, 4, 4)));
        }

        panel.Children.Add(tabs);
        DashBoard? board = m.Boards.FirstOrDefault(b => b.Name == _board) ?? m.Boards.FirstOrDefault();
        int rank = 1;
        foreach (DashRow r in board?.Top ?? [])
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            Color medal = rank switch { 1 => Rgb(0xFA, 0xCC, 0x15), 2 => Rgb(0xD4, 0xD4, 0xD8), _ => Rgb(0xD9, 0x8E, 0x4A) };
            var place = Label(rank.ToString(), 13, medal, FontWeights.Bold);
            place.Width = 16;
            place.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(place, Dock.Left);
            line.Children.Add(place);
            FrameworkElement face = Picture(r.Head, 22, r.Name, radius: 4);
            face.Margin = new Thickness(2, 0, 8, 0);
            DockPanel.SetDock(face, Dock.Left);
            line.Children.Add(face);
            var value = Label(r.Value, 13, Text, FontWeights.SemiBold);
            value.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(value, Dock.Right);
            line.Children.Add(value);
            var who = Label(r.Name.TrimStart('.'), 13, Text, trim: true);
            who.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(who);
            panel.Children.Add(line);
            rank++;
        }

        return panel;
    }

    private UIElement StorePanel(DashStore s)
    {
        var panel = new StackPanel();
        var top = new DockPanel();
        var month = Label(s.Month, 22, Text, FontWeights.Bold);
        month.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFontFamily");
        DockPanel.SetDock(month, Dock.Left);
        top.Children.Add(month);
        var goal = Label($"of {s.Goal} this month", 11.5, Muted);
        goal.VerticalAlignment = VerticalAlignment.Bottom;
        goal.Margin = new Thickness(6, 0, 0, 4);
        top.Children.Add(goal);
        panel.Children.Add(top);
        panel.Children.Add(Bar(s.GoalShare, Primary));
        panel.Children.Add(Label($"Today {s.Today} · {s.TodayCount} {(s.TodayCount == 1 ? "purchase" : "purchases")}", 11.5, Muted, margin: new Thickness(0, 6, 0, 10)));
        foreach (DashPurchase p in s.Latest.Take(3))
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            FrameworkElement face = Picture(p.Head, 22, p.Buyer, radius: 4);
            face.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(face, Dock.Left);
            line.Children.Add(face);
            var paid = Label(p.Paid, 12.5, OnlineGreen, FontWeights.SemiBold);
            paid.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(paid, Dock.Right);
            line.Children.Add(paid);
            var text = new StackPanel();
            text.Children.Add(Label(p.What, 12.5, Text, trim: true));
            text.Children.Add(Label($"{p.Buyer.TrimStart('.')} · {p.Ago}", 11, Muted, trim: true));
            line.Children.Add(text);
            panel.Children.Add(line);
        }

        return panel;
    }

    private UIElement ServersPanel(DashboardModel m)
    {
        var panel = new StackPanel();
        foreach (ServiceState s in m.Services)
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            (string word, Color color) = State(s.State);
            var state = Label(word, 12.5, color, FontWeights.SemiBold);
            DockPanel.SetDock(state, Dock.Right);
            line.Children.Add(state);
            line.Children.Add(Label(s.Name, 13, Text, trim: true));
            panel.Children.Add(line);
        }

        panel.Children.Add(Label("Java " + m.Java, 11.5, Muted, margin: new Thickness(0, 6, 0, 0)));
        panel.Children.Add(Label("Bedrock " + m.Bedrock, 11.5, Muted));
        return panel;
    }

    private void AddColumn(Grid columns, int index, string title, UIElement body, string? action, Action? clicked)
    {
        var card = new Border
        {
            Background = new SolidColorBrush(Surface),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 4),
            Margin = new Thickness(index == 0 ? 0 : 6, 0, index == 2 ? 0 : 6, 0),
        };
        var dock = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (action is not null && clicked is not null)
        {
            var link = Label(action, 11.5, Primary, FontWeights.SemiBold);
            DockPanel.SetDock(link, Dock.Right);
            Clickable(link, clicked);
            head.Children.Add(link);
        }

        head.Children.Add(Label(title, 13, Muted, FontWeights.SemiBold));
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        card.Child = dock;
        Grid.SetColumn(card, index);
        columns.Children.Add(card);
    }

    // ---- The Home widget -----------------------------------------------------------------------

    private UIElement BuildCompact(DashboardModel m)
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = new DockPanel();
        FrameworkElement logo = Picture(Fallback.Site + "/favicon-180.png", 20, null, radius: 4);
        logo.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(logo, Dock.Left);
        top.Children.Add(logo);
        var big = Label(m.Online == false ? "Down" : m.Players.ToString("N0"), 26, m.Online == false ? Red : Text, FontWeights.Bold);
        big.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFontFamily");
        big.Margin = new Thickness(8, 0, 6, 0);
        DockPanel.SetDock(big, Dock.Left);
        top.Children.Add(big);
        var sub = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        sub.Children.Add(Label(m.Online == false ? "UnstableMC" : "online on UnstableMC", 11.5, Text, trim: true));
        sub.Children.Add(Label($"peak {m.Peak24h} · {m.TodayPlayers:N0} today", 11, Muted, trim: true));
        top.Children.Add(sub);
        grid.Children.Add(top);

        var graph = new Sparkline(m.Series, Primary) { Margin = new Thickness(0, 6, 0, 6) };
        Grid.SetRow(graph, 1);
        grid.Children.Add(graph);

        var chips = new WrapPanel();
        foreach (DashTile t in m.Owner.Take(1))
        {
            chips.Children.Add(Chip(t.Value, Surface2, t.Tone == "bad" ? Red : OnlineGreen, null, margin: new Thickness(0, 0, 4, 4)));
        }

        if (m.Store is { } store)
        {
            chips.Children.Add(Chip($"{store.Today} today", Surface2, Text, null, margin: new Thickness(0, 0, 4, 4)));
        }

        chips.Children.Add(Chip($"KOTH {m.KothIn}", Surface2, Text, null, margin: new Thickness(0, 0, 4, 0)));
        chips.Children.Add(Chip($"Restart {m.RestartAt}", Surface2, Text, null, margin: new Thickness(0, 0, 4, 0)));
        if (m.Sale is { } sale)
        {
            chips.Children.Add(Chip($"{sale.Percent}% off", Primary, Colors.White, () => _actions.OpenUrl(sale.Url ?? Fallback.Store)));
        }

        Grid.SetRow(chips, 2);
        grid.Children.Add(chips);
        Clickable(_root, _actions.OpenPage, replace: true);
        return grid;
    }

    // ---- Small parts --------------------------------------------------------------------------

    private static FrameworkElement Tile(string label, string value, string detail, Color fill, Color text, Color? muted = null)
    {
        var tile = new Border { Background = new SolidColorBrush(fill), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 10) };
        var stack = new StackPanel();
        stack.Children.Add(Label(label, 11.5, muted ?? Muted));
        var v = Label(value, 22, text, FontWeights.Bold, trim: true);
        v.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFontFamily");
        stack.Children.Add(v);
        stack.Children.Add(Label(detail, 11, muted ?? Muted, trim: true));
        tile.Child = stack;
        return tile;
    }

    private static FrameworkElement Chip(string text, Color fill, Color fore, Action? clicked, Thickness? margin = null)
    {
        var chip = new Border
        {
            Background = new SolidColorBrush(fill),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 3, 8, 4),
            Margin = margin ?? new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Label(text, 11.5, fore, FontWeights.SemiBold),
        };
        if (clicked is not null)
        {
            Clickable(chip, clicked);
        }

        return chip;
    }

    private static FrameworkElement Bar(double share, Color color)
    {
        var track = new Grid { Height = 6, Margin = new Thickness(0, 6, 0, 0) };
        track.Children.Add(new Border { Background = new SolidColorBrush(Surface2), CornerRadius = new CornerRadius(3) });
        var fill = new Border { Background = new SolidColorBrush(color), CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
        track.SizeChanged += (_, e) => fill.Width = Math.Max(6, e.NewSize.Width * Math.Clamp(share, 0, 1));
        track.Children.Add(fill);
        return track;
    }

    private static StackPanel ServiceDots(DashboardModel m)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (ServiceState s in m.Services)
        {
            (string word, Color color) = State(s.State);
            var dot = new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(color), Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(dot);
            var name = Label(s.Name.Replace(" (PayNow)", ""), 11, Muted);
            name.ToolTip = $"{s.Name}: {word}";
            row.Children.Add(name);
        }

        return row;
    }

    private static (string Word, Color Color) State(string? state) => state switch
    {
        "up" => ("Up", OnlineGreen),
        "down" => ("Down", Red),
        "maintenance" => ("Maintenance", Amber),
        "pending" => ("Checking", Amber),
        _ => ("Unknown", Muted),
    };

    private static TextBlock Label(string text, double size, Color color, FontWeight? weight = null, bool trim = false, bool wrap = false, Thickness? margin = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = new SolidColorBrush(color),
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = trim ? TextTrimming.CharacterEllipsis : TextTrimming.None,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        Margin = margin ?? new Thickness(0),
    };

    private static TextBlock Muted_(string text, double size) => Label(text, size, Muted);

    private static void Clickable(FrameworkElement element, Action clicked, bool replace = false)
    {
        element.Cursor = Cursors.Hand;
        if (element is Panel { Background: null } panel)
        {
            panel.Background = Brushes.Transparent; // so the gaps between children take the click too
        }

        if (replace)
        {
            element.Tag = clicked;
            element.MouseLeftButtonUp -= OnTagClick;
            element.MouseLeftButtonUp += OnTagClick;
            return;
        }

        element.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Run(clicked);
        };
    }

    private static void OnTagClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Action clicked })
        {
            e.Handled = true;
            Run(clicked);
        }
    }

    // Plugin actions (opening links, the clipboard) can block briefly; keep them off the UI thread.
    private static void Run(Action action) => Task.Run(() =>
    {
        try
        {
            action();
        }
        catch
        {
            // The plugin logs its own failures.
        }
    });

    /// <summary>A player head or the logo, loaded once per address; a lettered square when there is none.</summary>
    internal static FrameworkElement Picture(string? url, double size, string? fallbackName, double radius)
    {
        var frame = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(radius),
            Background = new SolidColorBrush(Surface2),
            ClipToBounds = true,
        };
        string letter = (fallbackName ?? "?").TrimStart('.').FirstOrDefault(char.IsLetterOrDigit).ToString().ToUpperInvariant();
        frame.Child = new TextBlock
        {
            Text = letter == "\0" ? "?" : letter,
            FontSize = size * 0.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Muted),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (url is null || !url.StartsWith("https://", StringComparison.Ordinal))
        {
            return frame;
        }

        Task<ImageSource?> load = Images.GetOrAdd(url, LoadAsync);
        void Show(ImageSource? image)
        {
            if (image is not null)
            {
                RenderOptions.SetBitmapScalingMode(frame, size >= 28 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
                frame.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                frame.Child = null;
            }
        }

        if (load.IsCompletedSuccessfully)
        {
            Show(load.Result);
        }
        else
        {
            load.ContinueWith(t => frame.Dispatcher.BeginInvoke(() => Show(t.IsCompletedSuccessfully ? t.Result : null)), TaskScheduler.Default);
        }

        return frame;
    }

    private static async Task<ImageSource?> LoadAsync(string url)
    {
        try
        {
            byte[] data = await Http.GetByteArrayAsync(url).ConfigureAwait(false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(data);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
}

/// <summary>The 24-hour graph: a flat area under a 2 px line, with the peak marked.</summary>
internal sealed class Sparkline : FrameworkElement
{
    private readonly double[] _values;
    private readonly Color _color;

    public Sparkline(IReadOnlyList<double> values, Color color)
    {
        _values = [.. values];
        _color = color;
        MinHeight = 30;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (_values.Length < 2 || w <= 0 || h <= 0)
        {
            return;
        }

        double max = Math.Max(1, _values.Max()) * 1.12;
        Point At(int i) => new(i * w / (_values.Length - 1), h - (_values[i] / max * h));

        var area = new StreamGeometry();
        using (StreamGeometryContext g = area.Open())
        {
            g.BeginFigure(new Point(0, h), true, true);
            for (int i = 0; i < _values.Length; i++)
            {
                g.LineTo(At(i), false, true);
            }

            g.LineTo(new Point(w, h), false, false);
        }

        area.Freeze();
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x38, _color.R, _color.G, _color.B)), null, area);

        var line = new StreamGeometry();
        using (StreamGeometryContext g = line.Open())
        {
            g.BeginFigure(At(0), false, false);
            for (int i = 1; i < _values.Length; i++)
            {
                g.LineTo(At(i), true, true);
            }
        }

        line.Freeze();
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(_color), 2) { LineJoin = PenLineJoin.Round }, line);

        int peak = Array.IndexOf(_values, _values.Max());
        Point p = At(peak);
        dc.DrawEllipse(new SolidColorBrush(Colors.White), new Pen(new SolidColorBrush(_color), 2), p, 3.5, 3.5);
        Point last = At(_values.Length - 1);
        dc.DrawEllipse(new SolidColorBrush(_color), null, last, 3.5, 3.5);
    }
}
