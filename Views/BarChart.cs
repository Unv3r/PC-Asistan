using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PCAsistan.Views;

/// <summary>Basit dikey çubuk grafik (etiket + değer). Üzerine gelince değeri gösterir.</summary>
public class BarChart : FrameworkElement
{
    public List<(string label, double value)> Items { get; set; } = new();
    public Func<double, string> Format { get; set; } = v => v.ToString("0");
    public Color BarColor { get; set; } = Color.FromRgb(0x4F, 0x8C, 0xFF);
    public int HighlightIndex { get; set; } = -1;
    /// <summary>Etiketlerin yalnızca her n'inci tanesini yaz (çok çubuk varsa).</summary>
    public int LabelEvery { get; set; } = 1;

    private static readonly Typeface Font = new("Segoe UI");
    private static Brush Muted => (Brush)Application.Current.FindResource("TextSecondary");
    private static Pen Grid => new((Brush)Application.Current.FindResource("ChartGrid"), 1);
    private readonly List<Rect> _bars = new();
    private int _hover = -1;
    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };

    public BarChart() { ToolTip = _tip; }

    public void Refresh() => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        _bars.Clear();
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (w < 40 || h < 40 || Items.Count == 0) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        const double bottom = 20, top = 16;
        double ph = h - bottom - top;
        double max = Math.Max(Items.Max(i => i.value), 1e-9);
        dc.DrawLine(Grid, new Point(0, top + ph), new Point(w, top + ph));
        double slot = w / Items.Count, bw = Math.Max(2, Math.Min(48, slot * 0.62));
        for (int i = 0; i < Items.Count; i++)
        {
            var (label, value) = Items[i];
            double bh = value / max * ph;
            double x = i * slot + (slot - bw) / 2;
            var r = new Rect(x, top + ph - bh, bw, Math.Max(bh, value > 0 ? 2 : 0));
            byte a = (byte)(i == _hover || i == HighlightIndex ? 0xFF : 0xB0);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(a, BarColor.R, BarColor.G, BarColor.B)), null, r, 3, 3);
            _bars.Add(new Rect(i * slot, top, slot, ph));
            if (i % LabelEvery == 0)
            {
                var t = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 11, i == HighlightIndex ? (Brush)Application.Current.FindResource("TextPrimary") : Muted, dpi);
                dc.DrawText(t, new Point(i * slot + slot / 2 - t.Width / 2, h - bottom + 4));
            }
            if (value > 0 && slot > 34 && Items.Count <= 14)
            {
                var vt = new FormattedText(Format(value), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 10.5, Muted, dpi);
                dc.DrawText(vt, new Point(i * slot + slot / 2 - vt.Width / 2, Math.Max(0, r.Top - vt.Height - 1)));
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = _bars.FindIndex(b => b.Contains(e.GetPosition(this)));
        if (i == _hover) return;
        _hover = i;
        if (i >= 0) { _tip.Content = $"{Items[i].label}: {Format(Items[i].value)}"; _tip.IsOpen = true; }
        else _tip.IsOpen = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1; _tip.IsOpen = false; InvalidateVisual();
    }
}
