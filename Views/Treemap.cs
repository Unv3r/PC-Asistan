using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Klasör ağacını alanı orantılı dikdörtgenlerle gösteren "squarified" ağaç haritası. Tıklanan klasöre girer.</summary>
public class Treemap : FrameworkElement
{
    private DirNode? _node;
    private readonly List<(Rect rect, DirNode node, bool own)> _hits = new();
    private int _hover = -1;
    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };

    public event Action<DirNode>? NodeClicked;

    private static readonly Color[] Palette =
    {
        Color.FromRgb(0x4F, 0x8C, 0xFF), Color.FromRgb(0xB0, 0x7C, 0xFF), Color.FromRgb(0x3D, 0xD6, 0x8C),
        Color.FromRgb(0xF5, 0xB8, 0x3D), Color.FromRgb(0xFF, 0x6B, 0x8B), Color.FromRgb(0x2E, 0xC4, 0xD6),
        Color.FromRgb(0xFF, 0x8A, 0x4C), Color.FromRgb(0x8B, 0xD4, 0x50), Color.FromRgb(0xE0, 0x6B, 0xD6),
        Color.FromRgb(0x7C, 0x9C, 0xB8)
    };
    private static readonly Typeface Font = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface FontReg = new("Segoe UI");

    public Treemap()
    {
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 150);
        Cursor = Cursors.Hand;
    }

    public DirNode? Node
    {
        get => _node;
        set { _node = value; _hover = -1; InvalidateVisual(); }
    }

    private static List<(DirNode node, long size, bool own)> Items(DirNode n)
    {
        var list = n.Children.Where(c => c.Size > 0).Select(c => (c, c.Size, false)).ToList();
        if (n.OwnFilesSize > 0) list.Add((n, n.OwnFilesSize, true));
        return list.OrderByDescending(i => i.Item2).ToList();
    }

    protected override void OnRender(DrawingContext dc)
    {
        _hits.Clear();
        var area = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(Brushes.Transparent, null, area);
        if (_node == null || area.Width < 20 || area.Height < 20) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var items = Items(_node);
        var rects = Squarify(items.Select(i => (double)i.size).ToList(), area);
        for (int i = 0; i < items.Count; i++)
        {
            var r = rects[i];
            if (r.Width < 1 || r.Height < 1) continue;
            var (node, size, own) = items[i];
            var col = own ? Color.FromRgb(0x5A, 0x60, 0x70) : Palette[i % Palette.Length];
            var inner = new Rect(r.X + 1, r.Y + 1, Math.Max(0, r.Width - 2), Math.Max(0, r.Height - 2));
            byte a = (byte)(_hits.Count == _hover ? 0xFF : 0xC8);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(a, (byte)(col.R * 0.55), (byte)(col.G * 0.55), (byte)(col.B * 0.55))), null, inner, 3, 3);

            // İkinci seviye: alt klasörler daha açık tonla
            if (!own && inner.Width > 40 && inner.Height > 40 && node.Children.Count > 0)
            {
                var body = new Rect(inner.X + 3, inner.Y + 20, Math.Max(0, inner.Width - 6), Math.Max(0, inner.Height - 23));
                var sub = Items(node);
                var subRects = Squarify(sub.Select(s => (double)s.size).ToList(), body);
                for (int j = 0; j < sub.Count; j++)
                {
                    var sr = subRects[j];
                    if (sr.Width < 3 || sr.Height < 3) continue;
                    var sri = new Rect(sr.X + 1, sr.Y + 1, sr.Width - 2, sr.Height - 2);
                    var c2 = sub[j].own ? Color.FromArgb(0x60, col.R, col.G, col.B) : Color.FromArgb(0xB0, col.R, col.G, col.B);
                    dc.DrawRoundedRectangle(new SolidColorBrush(c2), null, sri, 2, 2);
                    if (sri.Width > 70 && sri.Height > 18)
                    {
                        var st = new FormattedText(sub[j].own ? Tr("(dosyalar)") : sub[j].node.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, FontReg, 10.5,
                                                   new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)), dpi)
                        { MaxTextWidth = sri.Width - 6, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                        dc.DrawText(st, new Point(sri.X + 3, sri.Y + 2));
                    }
                }
            }
            else if (!own)
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x90, col.R, col.G, col.B)), null,
                                        new Rect(inner.X + 2, inner.Y + 2, Math.Max(0, inner.Width - 4), Math.Max(0, inner.Height - 4)), 2, 2);
            }

            if (inner.Width > 50 && inner.Height > 16)
            {
                var label = (own ? Tr("(bu klasördeki dosyalar)") : node.Name) + "  " + Fmt.Bytes(size);
                var t = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, 12, Brushes.White, dpi)
                { MaxTextWidth = inner.Width - 8, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                dc.DrawText(t, new Point(inner.X + 4, inner.Y + 2));
            }
            _hits.Add((r, node, own));
        }
    }

    /// <summary>Bruls-Huizing-van Wijk squarified yerleşimi. Değerler büyükten küçüğe sıralı olmalı.</summary>
    private static List<Rect> Squarify(List<double> values, Rect area)
    {
        var result = new List<Rect>(values.Count);
        double total = values.Sum();
        if (total <= 0 || area.Width <= 0 || area.Height <= 0) { result.AddRange(values.Select(_ => Rect.Empty)); return result; }
        double scale = area.Width * area.Height / total;
        var areas = values.Select(v => v * scale).ToList();
        var free = area;
        int i = 0;
        while (i < areas.Count)
        {
            double side = Math.Min(free.Width, free.Height);
            if (side <= 0) { while (i++ < areas.Count) result.Add(Rect.Empty); break; }
            int end = i;
            double rowSum = 0, worst = double.MaxValue;
            while (end < areas.Count)
            {
                double s = rowSum + areas[end];
                double max = areas[i], min = areas[end]; // sıralı olduğundan
                double w = Math.Max(side * side * max / (s * s), s * s / (side * side * min));
                if (w > worst) break;
                worst = w; rowSum = s; end++;
            }
            double thick = rowSum / side;
            bool horizontal = free.Width >= free.Height; // satırı sol kenara dikey şerit olarak yerleştir
            double off = 0;
            for (int k = i; k < end; k++)
            {
                double len = areas[k] / thick;
                result.Add(horizontal
                    ? new Rect(free.X, free.Y + off, thick, len)
                    : new Rect(free.X + off, free.Y, len, thick));
                off += len;
            }
            free = horizontal
                ? new Rect(free.X + thick, free.Y, Math.Max(0, free.Width - thick), free.Height)
                : new Rect(free.X, free.Y + thick, free.Width, Math.Max(0, free.Height - thick));
            i = end;
        }
        return result;
    }

    private int HitIndex(Point p) => _hits.FindIndex(h => h.rect.Contains(p));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = HitIndex(e.GetPosition(this));
        if (i == _hover) return;
        _hover = i;
        if (i >= 0)
        {
            var (_, n, own) = _hits[i];
            long size = own ? n.OwnFilesSize : n.Size;
            double pct = _node is { Size: > 0 } ? size * 100.0 / _node.Size : 0;
            _tip.Content = (own ? n.FullPath + Tr("  (yalnızca bu klasördeki dosyalar)") : n.FullPath) + $"\n{Fmt.Bytes(size)}  ·  %{pct:0.#}" +
                           (!own && n.Children.Count > 0 ? Tr("\nİçine girmek için tıkla") : "");
            _tip.IsOpen = true;
        }
        else _tip.IsOpen = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1; _tip.IsOpen = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        int i = HitIndex(e.GetPosition(this));
        if (i < 0) return;
        var (_, n, own) = _hits[i];
        if (!own && (n.Children.Count > 0 || n.OwnFilesSize > 0)) { _tip.IsOpen = false; NodeClicked?.Invoke(n); }
    }
}
