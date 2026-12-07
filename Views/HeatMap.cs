using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PCAsistan.Views;

/// <summary>Days × 24 hours grid; each cell coloured by a 0 (good) … 1 (bad) score, grey when there's no data.</summary>
public class HeatMap : FrameworkElement
{
    /// <summary>Rows top to bottom; each row has 24 cells (null = no data) and a tooltip text per cell.</summary>
    public List<(string label, double?[] cells, string[] tips)> Rows { get; set; } = new();
    private readonly ToolTip _tip = new();
    private const double LabelW = 92, HeaderH = 18, Gap = 3;

    public HeatMap() { ToolTip = _tip; ToolTipService.SetInitialShowDelay(this, 100); }

    public void Refresh() { InvalidateMeasure(); InvalidateVisual(); }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 700 : available.Width, HeaderH + Math.Max(1, Rows.Count) * 22);

    private double CellW => Math.Max(8, (ActualWidth - LabelW) / 24);

    public static Color ScoreColor(double s)
    {
        // green → yellow → red
        s = Math.Clamp(s, 0, 1);
        Color a = Color.FromRgb(0x3D, 0xD6, 0x8C), m = Color.FromRgb(0xF5, 0xB8, 0x3D), z = Color.FromRgb(0xF2, 0x5F, 0x5C);
        Color L(Color x, Color y, double t) => Color.FromRgb((byte)(x.R + (y.R - x.R) * t), (byte)(x.G + (y.G - x.G) * t), (byte)(x.B + (y.B - x.B) * t));
        return s < 0.5 ? L(a, m, s * 2) : L(m, z, (s - 0.5) * 2);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var muted = (Brush)FindResource("TextSecondary");
        var empty = (Brush)FindResource("Track");
        double cw = CellW;
        for (int h = 0; h < 24; h += 3)
        {
            var ft = new FormattedText(h.ToString("00"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, muted, dpi);
            dc.DrawText(ft, new Point(LabelW + h * cw, 0));
        }
        for (int r = 0; r < Rows.Count; r++)
        {
            double y = HeaderH + r * 22;
            var (label, cells, _) = Rows[r];
            var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, muted, dpi);
            dc.DrawText(ft, new Point(0, y + (19 - ft.Height) / 2));
            for (int h = 0; h < 24; h++)
            {
                var rect = new Rect(LabelW + h * cw, y, Math.Max(1, cw - Gap), 19);
                var brush = cells[h] is double s ? new SolidColorBrush(ScoreColor(s)) : empty;
                dc.DrawRoundedRectangle(brush, null, rect, 3, 3);
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        int r = (int)((p.Y - HeaderH) / 22), h = (int)((p.X - LabelW) / CellW);
        if (p.Y < HeaderH || p.X < LabelW || r < 0 || r >= Rows.Count || h < 0 || h > 23) { _tip.IsOpen = false; return; }
        var tip = Rows[r].tips[h];
        _tip.Content = $"{Rows[r].label} {h:00}:00–{h:00}:59\n{tip}";
        _tip.IsOpen = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e) => _tip.IsOpen = false;
}
