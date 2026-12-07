using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace PCAsistan.Views;

/// <summary>Small builders for pages written in code (cards, stat tiles, read-only grids) so they match the XAML pages.</summary>
public static class Ui
{
    private static object R(string key) => Application.Current.FindResource(key);
    public static Brush Br(string key) => (Brush)R(key);
    public static Style St(string key) => (Style)R(key);

    public static StackPanel Page(string title, string subtitle, out ScrollViewer scroll, UIElement? headerRight = null)
    {
        var root = new StackPanel { Margin = new Thickness(28, 24, 16, 16) };
        var head = new DockPanel();
        if (headerRight != null) { DockPanel.SetDock(headerRight, Dock.Right); head.Children.Add(headerRight); }
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = title, Style = St("PageTitle") });
        titles.Children.Add(new TextBlock { Text = subtitle, Style = St("PageSubtitle"), TextWrapping = TextWrapping.Wrap });
        head.Children.Add(titles);
        root.Children.Add(head);
        scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
        return root;
    }

    /// <summary>A card with an upper-case title, optional controls on the right of the title, and content.</summary>
    public static Border Card(string title, UIElement? content, UIElement? right = null, string? note = null)
    {
        var sp = new StackPanel();
        var head = new DockPanel();
        if (right != null) { DockPanel.SetDock(right, Dock.Right); head.Children.Add(right); }
        head.Children.Add(new TextBlock { Text = title, Style = St("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        if (note != null) sp.Children.Add(new TextBlock { Text = note, Style = St("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) });
        if (content != null) sp.Children.Add(content);
        return new Border { Style = St("Card"), Child = sp };
    }

    public static StackPanel Row(params UIElement[] items)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) sp.Children.Add(i);
        return sp;
    }

    public static Button Btn(string text, RoutedEventHandler click, bool accent = false, double right = 8)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, right, 0) };
        if (accent) b.Style = St("AccentBtn");
        b.Click += click;
        return b;
    }

    /// <summary>Stat tile: small coloured title, big value, small note under it.</summary>
    public static Border Tile(string title, TextBlock value, TextBlock? note = null, string color = "#4F8CFF")
    {
        value.Style = St("BigValue");
        value.Margin = new Thickness(0, 6, 0, 0);
        if (value.Text.Length == 0) value.Text = "–";
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) });
        sp.Children.Add(value);
        if (note != null) { note.Style = St("Muted"); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 4, 0, 0); sp.Children.Add(note); }
        return new Border { Style = St("Card"), Child = sp };
    }

    /// <summary>Read-only DataGrid with (header, binding path, width) columns; width ≤ 0 means star.</summary>
    public static DataGrid Grid(double maxHeight, params (string header, string path, double width)[] cols)
    {
        var g = new DataGrid { MaxHeight = maxHeight, IsReadOnly = true, AutoGenerateColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column };
        foreach (var (h, p, w) in cols)
            g.Columns.Add(new DataGridTextColumn
            {
                Header = h, Binding = new Binding(p),
                Width = w <= 0 ? new DataGridLength(w == 0 ? 1 : -w, DataGridLengthUnitType.Star) : new DataGridLength(w)
            });
        return g;
    }

    public static TextBlock Muted(string text = "") => new() { Text = text, Style = St("Muted"), TextWrapping = TextWrapping.Wrap };
}
