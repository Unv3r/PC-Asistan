using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PCAsistan.Views;

/// <summary>A round gauge (0–100) with the value in the middle and a caption under it. Turns yellow/red past the thresholds.</summary>
public class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>Text in the middle; null shows "%value".</summary>
    public string? Text { get; set; }
    public string Caption { get; set; } = "";
    public string Sub { get; set; } = "";
    public double Warn { get; set; } = 70;
    public double Bad { get; set; } = 90;
    /// <summary>When true, a high value is good (e.g. a score).</summary>
    public bool HighIsGood { get; set; }
    public bool Empty { get; set; }
    public double Diameter { get; set; } = 112;

    private static readonly Typeface Font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Light = new("Segoe UI");
    public static readonly Color GoodC = Color.FromRgb(0x3D, 0xD6, 0x8C), WarnC = Color.FromRgb(0xF5, 0xB8, 0x3D), BadC = Color.FromRgb(0xF2, 0x5F, 0x5C);

    public void AnimateTo(double v, string? text = null, string? sub = null)
    {
        Text = text; if (sub != null) Sub = sub; Empty = false;
        BeginAnimation(ValueProperty, new DoubleAnimation(Math.Clamp(v, 0, 100), TimeSpan.FromMilliseconds(500)) { EasingFunction = new QuadraticEase() });
        InvalidateVisual();
    }

    public Color CurrentColor()
    {
        double v = Value;
        if (HighIsGood) return v >= Warn ? GoodC : v >= Bad ? WarnC : BadC;
        return v >= Bad ? BadC : v >= Warn ? WarnC : GoodC;
    }

    protected override Size MeasureOverride(Size available) => new(Diameter + 40, Diameter + 44);

    protected override void OnRender(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var c = new Point(ActualWidth / 2, Diameter / 2 + 2);
        double r = Diameter / 2 - 6;
        var track = (Brush)(TryFindResource("Track") ?? Brushes.DimGray);
        dc.DrawEllipse(null, new Pen(track, 10), c, r, r);
        var col = Empty ? Colors.Gray : CurrentColor();
        double v = Empty ? 0 : Math.Clamp(Value, 0, 100);
        if (v > 0.2)
        {
            double sweep = Math.Min(359.9, v / 100 * 360);
            Point P(double deg) { var a = (deg - 90) * Math.PI / 180; return new Point(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)); }
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(P(0), false, false);
                ctx.ArcTo(P(sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(col), 10) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        var fg = (Brush)(TryFindResource("TextPrimary") ?? Brushes.White);
        var muted = (Brush)(TryFindResource("TextSecondary") ?? Brushes.Gray);
        var txt = Empty ? "–" : Text ?? $"%{Value:0}";
        var big = new FormattedText(txt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, txt.Length > 5 ? 18 : 24, fg, dpi);
        double cy = c.Y - big.Height / 2 - (Sub.Length > 0 ? 7 : 0);
        dc.DrawText(big, new Point(c.X - big.Width / 2, cy));
        if (Sub.Length > 0)
        {
            var s = new FormattedText(Sub, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Light, 11, muted, dpi) { MaxTextWidth = r * 1.6, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(s, new Point(c.X - s.Width / 2, cy + big.Height - 2));
        }
        var cap = new FormattedText(Caption, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 13, fg, dpi) { MaxTextWidth = ActualWidth, Trimming = TextTrimming.CharacterEllipsis, MaxLineCount = 1 };
        dc.DrawText(cap, new Point(c.X - cap.Width / 2, Diameter + 12));
    }
}
