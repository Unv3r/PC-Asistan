using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PCAsistan.Views;

/// <summary>Rows of events over the last N days: one dot per day with events, bigger for more events.</summary>
public class DotTimeline : FrameworkElement
{
    public List<(string label, Color color, int[] counts)> Rows { get; set; } = new();
    public DateTime LastDay { get; set; } = DateTime.Today;
    private readonly ToolTip _tip = new();
    private const double LabelW = 170, HeaderH = 20, RowH = 26;

    public DotTimeline() { ToolTip = _tip; ToolTipService.SetInitialShowDelay(this, 100); }

    public void Refresh() { InvalidateMeasure(); InvalidateVisual(); }

    private int Days => Rows.Count == 0 ? 30 : Rows[0].counts.Length;
    private double ColW => Math.Max(6, (ActualWidth - LabelW) / Days);

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 700 : available.Width, HeaderH + Math.Max(1, Rows.Count) * RowH + 4);

    protected override void OnRender(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var muted = (Brush)FindResource("TextSecondary");
        var track = (Brush)FindResource("Track");
        var face = new Typeface("Segoe UI");
        double cw = ColW;
        int days = Days;
        // day labels every week, today at the right
        for (int i = days - 1; i >= 0; i -= 7)
        {
            var d = LastDay.AddDays(i - (days - 1));
            var ft = new FormattedText(i == days - 1 ? Tr("Bugün") : d.ToString("dd MMM", PCAsistan.Core.Loc.Culture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 10, muted, dpi);
            dc.DrawText(ft, new Point(Math.Min(ActualWidth - ft.Width, Math.Max(LabelW, LabelW + i * cw + cw / 2 - ft.Width / 2)), 0));
        }
        int max = Math.Max(1, Rows.SelectMany(r => r.counts).DefaultIfEmpty(1).Max());
        for (int r = 0; r < Rows.Count; r++)
        {
            var (label, color, counts) = Rows[r];
            double y = HeaderH + r * RowH + RowH / 2;
            var ft = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 12, muted, dpi) { MaxTextWidth = LabelW - 10, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(ft, new Point(0, y - ft.Height / 2));
            dc.DrawRectangle(track, null, new Rect(LabelW, y - 0.5, days * cw, 1));
            var brush = new SolidColorBrush(color);
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] == 0) continue;
                double rad = 3.5 + 6.5 * Math.Sqrt(counts[i] / (double)max);
                dc.DrawEllipse(brush, null, new Point(LabelW + i * cw + cw / 2, y), rad, rad);
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        int r = (int)((p.Y - HeaderH) / RowH), i = (int)((p.X - LabelW) / ColW);
        if (p.Y < HeaderH || p.X < LabelW || r < 0 || r >= Rows.Count || i < 0 || i >= Days || Rows[r].counts[i] == 0) { _tip.IsOpen = false; return; }
        var d = LastDay.AddDays(i - (Days - 1));
        _tip.Content = $"{d.ToString("dd MMMM ddd", PCAsistan.Core.Loc.Culture)}\n{Rows[r].label}: {Rows[r].counts[i]}";
        _tip.IsOpen = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e) => _tip.IsOpen = false;
}
