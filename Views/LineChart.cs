using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace PCAsistan.Views;

/// <summary>Basit, bağımlılıksız çizgi grafik: zaman ekseni + değer ekseni + ızgara.</summary>
public class LineChart : FrameworkElement
{
    public List<(DateTime x, double y)> Points { get; set; } = new();
    public double? MinY { get; set; }
    public double? MaxY { get; set; }
    public string Unit { get; set; } = "%";
    public Color LineColor { get; set; } = Color.FromRgb(0x4F, 0x8C, 0xFF);
    public string DateFormat { get; set; } = "MMM yy";
    public bool StepLine { get; set; }
    /// <summary>False ise ızgara/etiket çizilmez: başka bir grafiğin üstüne ikinci seri olarak bindirmek için.</summary>
    public bool ShowAxes { get; set; } = true;

    private static readonly Typeface Font = new("Segoe UI");
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xAE));
    private static readonly Pen Grid = new(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1);

    public void Refresh() => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 50 || h < 40) return;
        const double left = 44, bottom = 22, top = 8, right = 10;
        double pw = w - left - right, ph = h - top - bottom;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (Points.Count == 0)
        {
            if (!ShowAxes) return;
            var t = new FormattedText(Tr("Veri yok"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 12, Muted, dpi);
            dc.DrawText(t, new Point(w / 2 - t.Width / 2, h / 2 - t.Height / 2));
            return;
        }

        double minY = MinY ?? Points.Min(p => p.y), maxY = MaxY ?? Points.Max(p => p.y);
        if (maxY - minY < 1e-6) { maxY += 1; minY -= 1; }
        long minX = Points.Min(p => p.x).Ticks, maxX = Points.Max(p => p.x).Ticks;
        if (maxX == minX) maxX = minX + TimeSpan.TicksPerDay;
        double X(DateTime d) => left + (d.Ticks - minX) / (double)(maxX - minX) * pw;
        double Y(double v) => top + (1 - (v - minY) / (maxY - minY)) * ph;

        // Yatay ızgara ve etiketler
        for (int i = 0; i <= 4 && ShowAxes; i++)
        {
            double v = minY + (maxY - minY) * i / 4;
            double y = Y(v);
            dc.DrawLine(Grid, new Point(left, y), new Point(w - right, y));
            var t = new FormattedText($"{v:0}{Unit}", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 11, Muted, dpi);
            dc.DrawText(t, new Point(left - t.Width - 6, y - t.Height / 2));
        }
        // Zaman etiketleri
        for (int i = 0; i <= 4 && ShowAxes; i++)
        {
            var d = new DateTime(minX + (maxX - minX) * i / 4);
            var t = new FormattedText(d.ToString(DateFormat, PCAsistan.Core.Loc.Culture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 11, Muted, dpi);
            double x = Math.Clamp(X(d) - t.Width / 2, left, w - right - t.Width);
            dc.DrawText(t, new Point(x, h - bottom + 5));
        }

        // Çizgi + dolgu
        var sorted = Points.OrderBy(p => p.x).ToList();
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(X(sorted[0].x), Y(sorted[0].y)), false, false);
            for (int i = 1; i < sorted.Count; i++)
            {
                if (StepLine) ctx.LineTo(new Point(X(sorted[i].x), Y(sorted[i - 1].y)), true, false);
                ctx.LineTo(new Point(X(sorted[i].x), Y(sorted[i].y)), true, false);
            }
        }
        var fill = new StreamGeometry();
        using (var ctx = fill.Open())
        {
            ctx.BeginFigure(new Point(X(sorted[0].x), top + ph), true, true);
            ctx.LineTo(new Point(X(sorted[0].x), Y(sorted[0].y)), false, false);
            for (int i = 1; i < sorted.Count; i++)
            {
                if (StepLine) ctx.LineTo(new Point(X(sorted[i].x), Y(sorted[i - 1].y)), false, false);
                ctx.LineTo(new Point(X(sorted[i].x), Y(sorted[i].y)), false, false);
            }
            ctx.LineTo(new Point(X(sorted[^1].x), top + ph), false, false);
        }
        var grad = new LinearGradientBrush(Color.FromArgb(0x55, LineColor.R, LineColor.G, LineColor.B),
                                           Color.FromArgb(0x00, LineColor.R, LineColor.G, LineColor.B), 90);
        dc.DrawGeometry(grad, null, fill);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(LineColor), 2) { LineJoin = PenLineJoin.Round }, geo);
    }
}
