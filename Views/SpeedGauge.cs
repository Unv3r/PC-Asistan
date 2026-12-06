using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PCAsistan.Views;

/// <summary>
/// A speedometer-style gauge for the speed test: a 270° arc with a stepped scale (0–1000 Mbps,
/// so both slow and fast connections move the needle visibly), the live value in the middle.
/// </summary>
public class SpeedGauge : FrameworkElement
{
    private static readonly double[] Marks = { 0, 5, 10, 25, 50, 100, 250, 500, 1000 };

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(SpeedGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Shown value in Mbps (animate it with <see cref="AnimateTo"/>).</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public string Caption { get; set; } = "";
    public string Unit { get; set; } = "Mbps";
    public Color ArcColor { get; set; } = Color.FromRgb(0x4F, 0x8C, 0xFF);

    public void AnimateTo(double v) =>
        BeginAnimation(ValueProperty, new DoubleAnimation(v, TimeSpan.FromMilliseconds(400)) { EasingFunction = new QuadraticEase() });

    public void Reset(string caption, Color color)
    {
        BeginAnimation(ValueProperty, null);
        Value = 0;
        Caption = caption;
        ArcColor = color;
        InvalidateVisual();
    }

    public void SetCaption(string caption, Color color)
    {
        Caption = caption;
        ArcColor = color;
        InvalidateVisual();
    }

    /// <summary>0–1 position on the arc: equal spacing between the scale marks.</summary>
    private static double Position(double v)
    {
        if (v <= 0) return 0;
        for (int i = 1; i < Marks.Length; i++)
            if (v <= Marks[i]) return (i - 1 + (v - Marks[i - 1]) / (Marks[i] - Marks[i - 1])) / (Marks.Length - 1);
        return 1;
    }

    private const double Start = 135, Sweep = 270;

    private static Point OnCircle(Point c, double r, double deg)
    {
        var a = deg * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
    }

    private static Geometry Arc(Point c, double r, double from, double sweep)
    {
        sweep = Math.Max(0.01, Math.Min(sweep, 359.99));
        var g = new StreamGeometry();
        using var ctx = g.Open();
        ctx.BeginFigure(OnCircle(c, r, from), false, false);
        ctx.ArcTo(OnCircle(c, r, from + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        g.Freeze();
        return g;
    }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 280 : Math.Min(available.Width, 280), 240);

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight / 0.86);
        var c = new Point(ActualWidth / 2, size / 2 + 4);
        double r = size / 2 - 20;
        const double thick = 14;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var muted = (Brush)FindResource("TextSecondary");
        var primary = (Brush)FindResource("TextPrimary");
        var track = (Brush)FindResource("Track");

        dc.DrawGeometry(null, new Pen(track, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, Start, Sweep));
        double pos = Position(Value);
        if (pos > 0.002)
        {
            var brush = new LinearGradientBrush(Color.FromArgb(0xB0, ArcColor.R, ArcColor.G, ArcColor.B), ArcColor, 0);
            dc.DrawGeometry(null, new Pen(brush, thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, Start, Sweep * pos));
            // Glowing dot at the tip
            var tip = OnCircle(c, r, Start + Sweep * pos);
            dc.DrawEllipse(Brushes.White, null, tip, 4, 4);
        }

        // Scale labels inside the arc
        for (int i = 0; i < Marks.Length; i++)
        {
            var p = OnCircle(c, r - 26, Start + Sweep * i / (Marks.Length - 1));
            var ft = new FormattedText(Marks[i].ToString("0", CultureInfo.InvariantCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 10, muted, dpi);
            dc.DrawText(ft, new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2));
        }

        // Value in the middle
        string text = Value <= 0 ? "–" : Value < 10 ? Value.ToString("0.0", CultureInfo.CurrentCulture) : Value.ToString("0", CultureInfo.CurrentCulture);
        var big = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size * 0.17, primary, dpi);
        dc.DrawText(big, new Point(c.X - big.Width / 2, c.Y - big.Height / 2 - 6));
        var unit = new FormattedText(Unit, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, muted, dpi);
        dc.DrawText(unit, new Point(c.X - unit.Width / 2, c.Y + big.Height / 2 - 8));
        if (Caption.Length > 0)
        {
            var cap = new FormattedText(Caption, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 13,
                new SolidColorBrush(ArcColor), dpi);
            dc.DrawText(cap, new Point(c.X - cap.Width / 2, c.Y + r * 0.62));
        }
    }
}
