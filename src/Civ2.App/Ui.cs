using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Civ2.App;

/// <summary>Small building blocks so that the screens can be written compactly in code.</summary>
static class Ui
{
    static readonly ConcurrentDictionary<string, SolidColorBrush> Brushes_ = [];
    public static SolidColorBrush Br(string hex) => Brushes_.GetOrAdd(hex, h => { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); b.Freeze(); return b; });

    public static readonly Brush Ink = Br("#EDE3CC"), Dim = Br("#A89A7E"), Gold = Br("#D8B25A"), Good = Br("#8CC56A"), Bad = Br("#E07A5F"),
        Panel = Br("#F21E1812"), Card = Br("#2C2319"), CardLight = Br("#3A2E20"), Edge = Br("#5C4A30"), Back = Br("#14100B");
    public static readonly Brush FoodC = Br("#9CCB5C"), ProdC = Br("#D99A5B"), ComC = Br("#E8CF5A"), SciC = Br("#79B8E0"), CulC = Br("#C792D6");

    public static readonly FontFamily Emoji = new("Segoe UI Emoji");
    public static readonly FontFamily Title = new("Georgia");

    public static string N(double v) => v.ToString(Math.Abs(v) < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);
    public static string Turns(double n) => n >= 999 ? "never" : n == 1 ? "1 turn" : $"{N(n)} turns";
    public static string Sign(double v) => (v >= 0 ? "+" : "") + N(v);

    public static TextBlock T(string text, double size = 13, Brush? fg = null, bool bold = false, double top = 0) => new()
    {
        Text = text, FontSize = size, Foreground = fg ?? Ink, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, Margin = new(0, top, 0, 0), VerticalAlignment = VerticalAlignment.Center
    };
    public static TextBlock H(string text, double size = 17, double top = 10) { var t = T(text, size, Gold, true, top); t.FontFamily = Title; return t; }
    public static TextBlock Icon(string glyph, double size = 16, Brush? fg = null) => new()
    {
        Text = glyph, FontFamily = Emoji, FontSize = size, Foreground = fg ?? Ink, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center
    };

    public static Button B(object content, Action click, bool enabled = true, object? tip = null)
    {
        var b = new Button { Content = content, IsEnabled = enabled, ToolTip = tip };
        ToolTipService.SetShowOnDisabled(b, true);
        ToolTipService.SetInitialShowDelay(b, 250);
        b.Click += (_, _) => click();
        return b;
    }

    public static StackPanel V(params UIElement?[] items) => Fill(new StackPanel(), items);
    public static StackPanel Row(params UIElement?[] items) => Fill(new StackPanel { Orientation = Orientation.Horizontal }, items);
    public static WrapPanel Wrap(params UIElement?[] items) => Fill(new WrapPanel(), items);
    static TP Fill<TP>(TP p, UIElement?[] items) where TP : Panel { foreach (var i in items) if (i != null) p.Children.Add(i); return p; }

    public static Border CardOf(UIElement child, Brush? bg = null, Brush? edge = null, double pad = 8) => new()
    {
        Child = child, Background = bg ?? Card, BorderBrush = edge ?? Edge, BorderThickness = new(1), CornerRadius = new(5), Padding = new(pad), Margin = new(3)
    };

    public static ScrollViewer Scroll(UIElement child, bool horizontal = false) => new()
    {
        Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled, Focusable = false
    };

    /// <summary>Horizontal grid; widths: positive = star weight, negative = fixed pixels, 0 = auto.</summary>
    public static Grid Cols(double[] widths, params UIElement?[] items)
    {
        var g = new Grid();
        for (int i = 0; i < items.Length; i++)
        {
            double w = widths[i];
            g.ColumnDefinitions.Add(new() { Width = w == 0 ? GridLength.Auto : w < 0 ? new(-w) : new(w, GridUnitType.Star) });
            if (items[i] is not { } e) continue;
            Grid.SetColumn(e, i); g.Children.Add(e);
        }
        return g;
    }
    public static Grid Rows(double[] heights, params UIElement?[] items)
    {
        var g = new Grid();
        for (int i = 0; i < items.Length; i++)
        {
            double h = heights[i];
            g.RowDefinitions.Add(new() { Height = h == 0 ? GridLength.Auto : h < 0 ? new(-h) : new(h, GridUnitType.Star) });
            if (items[i] is not { } e) continue;
            Grid.SetRow(e, i); g.Children.Add(e);
        }
        return g;
    }

    public static Grid Bar(double share, Brush fill, string text, double height = 18)
    {
        share = double.IsFinite(share) ? Math.Clamp(share, 0, 1) : 0;
        var g = new Grid { Height = height, Margin = new(0, 2, 0, 2) };
        g.Children.Add(new Border { Background = Back, CornerRadius = new(3), BorderBrush = Edge, BorderThickness = new(1) });
        var inner = Cols([Math.Max(share, 0.0001), Math.Max(1 - share, 0.0001)], new Border { Background = fill, CornerRadius = new(3), Opacity = 0.75 }, null);
        g.Children.Add(inner);
        var t = T(text, height < 16 ? 10 : 11.5); t.HorizontalAlignment = HorizontalAlignment.Center; t.TextWrapping = TextWrapping.NoWrap;
        g.Children.Add(t);
        return g;
    }

    public static T2 With<T2>(this T2 e, Action<T2> set) { set(e); return e; }
}
