using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PCAsistan.Views;

/// <summary>Ring meter for Wi-Fi signal strength (dBm): colour and fill follow the level, number in the middle.</summary>
public class SignalMeter : FrameworkElement
{
    public static readonly DependencyProperty DbmProperty = DependencyProperty.Register(nameof(Dbm), typeof(double), typeof(SignalMeter),
        new FrameworkPropertyMetadata(-100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Dbm { get => (double)GetValue(DbmProperty); set => SetValue(DbmProperty, value); }
    public bool HasValue { get; set; }

    public void AnimateTo(double dbm)
    {
        HasValue = true;
        BeginAnimation(DbmProperty, new DoubleAnimation(dbm, TimeSpan.FromMilliseconds(500)) { EasingFunction = new QuadraticEase() });
    }

    public void Clear() { BeginAnimation(DbmProperty, null); HasValue = false; Dbm = -100; }

    public static double Quality(double dbm) => Math.Clamp((dbm + 90) / 60, 0, 1);   // -90 → 0, -30 → 1

    public static (string text, Color color) Level(double dbm) =>
        dbm >= -55 ? (Tr("Çok iyi"), Color.FromRgb(0x3D, 0xD6, 0x8C)) :
        dbm >= -65 ? (Tr("İyi"), Color.FromRgb(0x8B, 0xD6, 0x5A)) :
        dbm >= -72 ? (Tr("Orta"), Color.FromRgb(0xF5, 0xB8, 0x3D)) :
        dbm >= -80 ? (Tr("Zayıf"), Color.FromRgb(0xF2, 0x8B, 0x4C)) : (Tr("Çok zayıf"), Color.FromRgb(0xF2, 0x5F, 0x5C));

    protected override Size MeasureOverride(Size a) => new(220, 220);

    private static Point On(Point c, double r, double deg) { var a = deg * Math.PI / 180; return new(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)); }

    private static Geometry Arc(Point c, double r, double from, double sweep)
    {
        sweep = Math.Clamp(sweep, 0.01, 359.99);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(On(c, r, from), false, false);
            ctx.ArcTo(On(c, r, from + sweep), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size / 2 - 14;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var track = (Brush)FindResource("Track");
        var primary = (Brush)FindResource("TextPrimary");
        var muted = (Brush)FindResource("TextSecondary");
        dc.DrawGeometry(null, new Pen(track, 16) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, 135, 270));
        var (text, color) = Level(Dbm);
        if (HasValue)
        {
            double q = Quality(Dbm);
            if (q > 0.005)
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(color), 16) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Arc(c, r, 135, 270 * q));
        }
        var tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var big = new FormattedText(HasValue ? Dbm.ToString("0", CultureInfo.InvariantCulture) : "–", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, size * 0.2, primary, dpi);
        dc.DrawText(big, new Point(c.X - big.Width / 2, c.Y - big.Height / 2 - 10));
        var unit = new FormattedText("dBm", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 13, muted, dpi);
        dc.DrawText(unit, new Point(c.X - unit.Width / 2, c.Y + big.Height / 2 - 14));
        if (HasValue)
        {
            var cap = new FormattedText(text + "  ·  %" + (Quality(Dbm) * 100).ToString("0"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 14, new SolidColorBrush(color), dpi);
            dc.DrawText(cap, new Point(c.X - cap.Width / 2, c.Y + r * 0.62));
        }
    }
}

/// <summary>Who uses which Wi-Fi channel: each network drawn as a curve over its channel, height = signal strength.</summary>
public class ChannelMap : FrameworkElement
{
    public record Net(string Ssid, int Channel, int Rssi, bool Mine);

    public List<Net> Networks { get; set; } = new();
    public bool FiveGhz { get; set; }
    public int? Suggested { get; set; }

    public static readonly int[] Ch5 = { 36, 40, 44, 48, 52, 56, 60, 64, 100, 104, 108, 112, 116, 120, 124, 128, 132, 136, 140, 144, 149, 153, 157, 161, 165 };
    private const double Left = 40, Bottom = 26, Top = 10;

    public void Refresh() => InvalidateVisual();

    protected override Size MeasureOverride(Size a) => new(double.IsInfinity(a.Width) ? 800 : a.Width, 300);

    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x4F, 0x8C, 0xFF), Color.FromRgb(0xBA, 0x8C, 0xFF), Color.FromRgb(0x3D, 0xC8, 0xD6), Color.FromRgb(0xF5, 0xB8, 0x3D),
        Color.FromRgb(0xF2, 0x8B, 0xB0), Color.FromRgb(0x8B, 0xD6, 0x5A), Color.FromRgb(0xF2, 0x8B, 0x4C), Color.FromRgb(0x9A, 0xA7, 0xBD)
    };

    private static Color ColorFor(string ssid) => Palette[(int)((uint)ssid.GetHashCode() % (uint)Palette.Length)];

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth - Left - 8, h = ActualHeight - Bottom - Top;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var muted = (Brush)FindResource("TextSecondary");
        var grid = new Pen((Brush)FindResource("Track"), 1);
        var accent = ((SolidColorBrush)FindResource("Accent")).Color;
        double Y(double dbm) => Top + h * (1 - Math.Clamp((dbm + 100) / 70, 0, 1));   // -100 … -30

        foreach (var db in new[] { -90, -80, -70, -60, -50, -40 })
        {
            dc.DrawLine(grid, new Point(Left, Y(db)), new Point(Left + w, Y(db)));
            var ft = new FormattedText(db.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, muted, dpi);
            dc.DrawText(ft, new Point(Left - ft.Width - 6, Y(db) - ft.Height / 2));
        }

        // x scale
        Func<int, double> X;
        double slot;
        if (!FiveGhz)
        {
            slot = w / 16;   // channels -1 … 15
            X = ch => Left + (ch + 1) * slot;
            for (int ch = 1; ch <= 13; ch++) Label(ch, X(ch));
        }
        else
        {
            slot = w / Ch5.Length;
            X = ch => { int i = Array.IndexOf(Ch5, ch); if (i < 0) i = Array.FindIndex(Ch5, c => c > ch); if (i < 0) i = Ch5.Length - 1; return Left + (i + 0.5) * slot; };
            foreach (var ch in Ch5) Label(ch, X(ch));
        }
        void Label(int ch, double x)
        {
            bool sug = Suggested == ch;
            var ft = new FormattedText(ch.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, sug ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), 11,
                sug ? new SolidColorBrush(Color.FromRgb(0x3D, 0xD6, 0x8C)) : muted, dpi);
            dc.DrawText(ft, new Point(x - ft.Width / 2, Top + h + 6));
        }

        if (Suggested is int s)
        {
            double x = X(s), half = FiveGhz ? slot * 0.5 : slot * 2;
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x1A, 0x3D, 0xD6, 0x8C)), null, new Rect(x - half, Top, half * 2, h));
        }

        // weakest first so strong networks are drawn on top; label the strongest few
        var nets = Networks.Where(n => FiveGhz ? n.Channel > 14 && n.Channel < 180 : n.Channel is >= 1 and <= 14).OrderBy(n => n.Rssi).ToList();
        var labels = new List<(Net n, Color col, double x, double y)>();
        foreach (var n in nets)
        {
            var col = n.Mine ? accent : ColorFor(n.Ssid);
            double x = X(n.Channel), peak = Y(n.Rssi), baseY = Top + h;
            double half = FiveGhz ? slot * 0.45 : slot * 2;   // 2.4 GHz networks are 22 MHz wide: ±2 channels
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(x - half, baseY), true, true);
                if (FiveGhz)
                {
                    ctx.LineTo(new Point(x - half * 0.8, peak), true, false);
                    ctx.LineTo(new Point(x + half * 0.8, peak), true, false);
                }
                else ctx.BezierTo(new Point(x - half * 0.5, peak - (baseY - peak) * 0.3), new Point(x + half * 0.5, peak - (baseY - peak) * 0.3), new Point(x + half, baseY), true, false);
                ctx.LineTo(new Point(x + half, baseY), true, false);
            }
            g.Freeze();
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(n.Mine ? (byte)0x55 : (byte)0x22, col.R, col.G, col.B)),
                new Pen(new SolidColorBrush(col), n.Mine ? 2.5 : 1.2), g);
            labels.Add((n, col, x, FiveGhz ? peak : peak - (baseY - peak) * 0.22));
        }
        // names: yours first, then strongest; skip a name that would overlap one already drawn
        var used = new List<Rect>();
        foreach (var (n, col, x, top) in labels.OrderByDescending(l => l.n.Mine).ThenByDescending(l => l.n.Rssi))
        {
            var name = n.Ssid.Length == 0 ? Tr("(gizli ağ)") : n.Ssid.Length > 18 ? n.Ssid[..17] + "…" : n.Ssid;
            var ft = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, n.Mine ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), n.Mine ? 12 : 10,
                new SolidColorBrush(col), dpi);
            double lx = Math.Clamp(x - ft.Width / 2, Left, Left + w - ft.Width);
            Rect? spot = null;
            for (int k = 0; k < 3 && spot == null; k++)
            {
                var r = new Rect(lx, Math.Max(0, top - ft.Height - 2 - k * (ft.Height + 1)), ft.Width, ft.Height);
                if (!used.Any(u => u.IntersectsWith(r))) spot = r;
            }
            if (spot is not Rect s0) { if (!n.Mine) continue; s0 = new Rect(lx, Math.Max(0, top - ft.Height - 2), ft.Width, ft.Height); }
            used.Add(s0);
            dc.DrawText(ft, s0.TopLeft);
        }
    }

    /// <summary>Least-used channel: 2.4 GHz picks among 1/6/11 (the only non-overlapping ones), 5 GHz among all.</summary>
    public static int BestChannel(List<Net> nets, bool five, bool includeDfs)
    {
        double Load(int ch) => nets.Where(n => !n.Mine).Sum(n =>
        {
            double p = Math.Pow(10, n.Rssi / 10.0);
            if (five) return n.Channel == ch ? p : 0;
            int d = Math.Abs(n.Channel - ch);
            return d >= 5 || n.Channel > 14 ? 0 : p * (1 - d / 5.0);
        });
        var cands = five ? Ch5.Where(c => includeDfs || c is <= 48 or >= 149).ToArray() : new[] { 1, 6, 11 };
        return cands.OrderBy(Load).ThenBy(c => c).First();
    }
}
