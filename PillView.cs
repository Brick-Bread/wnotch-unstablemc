using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Documents;
using System.Windows.Shapes;

namespace UnstableMcNotch;

/// <summary>What the drawn closed pill shows (owner mode). Plain data, no WPF.</summary>
internal sealed record PillModel
{
    public bool? Online { get; init; }
    public int Players { get; init; }
    public IReadOnlyList<double> Series { get; init; } = [];
    public double? Tps { get; init; }
    public double? Mspt { get; init; }
    public string? Today { get; init; }
    public int Reports { get; init; }
    public int Staff { get; init; }
    public IReadOnlyList<string> Down { get; init; } = [];
}

/// <summary>
/// The closed pill as a strip of server facts: logo, players with a small 24-hour graph, main's TPS,
/// today's takings, reports waiting and staff online. About 20 DIPs tall; colours follow the notch's
/// theme except the brand magenta of the graph and the state dots. UI thread only.
/// </summary>
internal sealed class PillView
{
    public const double Width = 470;

    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Height = 20 };
    private readonly Grid _root = new() { Height = 20, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true };

    public PillView()
    {
        _root.Children.Add(_row);
        _root.SetResourceReference(TextElement.FontFamilyProperty, "UiFontFamily");
    }

    public FrameworkElement Element => _root;

    public void Apply(PillModel m)
    {
        _row.Children.Clear();
        FrameworkElement logo = DashboardView.Picture(Fallback.Site + "/favicon-32.png", 16, "U", radius: 4);
        logo.VerticalAlignment = VerticalAlignment.Center;
        _row.Children.Add(logo);

        if (m.Online == false)
        {
            Add(Text("UnstableMC down", 13, FontWeights.SemiBold, DashboardView.Red), 8);
            return;
        }

        Add(Text(m.Players.ToString("N0"), 14, FontWeights.Bold), 7);
        Add(Quiet("online", 11.5), 4);
        if (m.Series.Count > 1)
        {
            var graph = new Sparkline(m.Series, DashboardView.Primary) { Width = 54, Height = 14, VerticalAlignment = VerticalAlignment.Center };
            Add(graph, 8);
        }

        if (m.Down.Count > 0)
        {
            Divider();
            Add(Dot(DashboardView.Red), 0);
            Add(Text(m.Down.Count == 1 ? $"{m.Down[0]} down" : $"{m.Down.Count} down", 12.5, FontWeights.SemiBold, DashboardView.Red), 5);
        }

        if (m.Tps is double tps)
        {
            Divider();
            Color health = tps >= 18 ? DashboardView.OnlineGreen : tps >= 15 ? DashboardView.Amber : DashboardView.Red;
            Add(Dot(health), 0);
            Add(Text(tps >= 19.95 ? "20" : tps.ToString("0.0"), 12.5, FontWeights.SemiBold), 5);
            Add(Quiet("TPS", 11), 3);
        }

        if (m.Today is not null)
        {
            Divider();
            Add(Icon(""), 0);
            Add(Text(m.Today, 12.5, FontWeights.SemiBold), 5);
            Add(Quiet("today", 11), 3);
        }

        Divider();
        Add(Icon("", m.Reports > 0 ? DashboardView.Amber : null), 0);
        Add(Text(m.Reports.ToString(), 12.5, FontWeights.SemiBold, m.Reports > 0 ? DashboardView.Amber : null), 5);

        Divider();
        Add(Icon(""), 0);
        Add(Text(m.Staff.ToString(), 12.5, FontWeights.SemiBold, m.Staff == 0 ? DashboardView.Amber : null), 5);
    }

    private void Add(FrameworkElement element, double left)
    {
        element.Margin = new Thickness(left, 0, 0, 0);
        element.VerticalAlignment = VerticalAlignment.Center;
        _row.Children.Add(element);
    }

    private void Divider()
    {
        var line = new Rectangle { Width = 1, Height = 12, Opacity = 0.3 };
        line.SetResourceReference(Shape.FillProperty, "SecondaryTextBrush");
        Add(line, 10);
        _row.Children[^1].SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 10, 0));
    }

    private static TextBlock Text(string text, double size, FontWeight weight, Color? color = null)
    {
        var block = new TextBlock { Text = text, FontSize = size, FontWeight = weight };
        if (color is { } c)
        {
            block.Foreground = new SolidColorBrush(c);
        }
        else
        {
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        }

        return block;
    }

    private static TextBlock Quiet(string text, double size)
    {
        var block = new TextBlock { Text = text, FontSize = size };
        block.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        return block;
    }

    private static TextBlock Icon(string glyph, Color? color = null)
    {
        TextBlock block = Text(glyph, 12, FontWeights.Normal, color);
        block.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        if (color is null)
        {
            block.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryTextBrush");
        }

        return block;
    }

    private static Ellipse Dot(Color color) => new() { Width = 7, Height = 7, Fill = new SolidColorBrush(color) };
}
