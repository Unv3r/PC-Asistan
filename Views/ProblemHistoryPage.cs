using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>"Why is my PC acting up?" — the last 30 days of crashes, freezes and errors in plain language.</summary>
public static class ProblemHistoryPage
{
    private const int Days = 30;

    public static FindingsView Create() => new(
        Tr("Sorun Geçmişi"),
        Trf("Son {0} günde çöken ve donan programlar, beklenmedik kapanmalar, mavi ekranlar, disk ve donanım hataları. Windows bunları olay günlüklerine yazar ama kimseye göstermez; burada sade bir dille ve ne yapman gerektiğiyle birlikte listelenir.", Days),
        p => ProblemHistory.Scan(Days, p).Select(x => new Finding
        {
            Name = x.Subject, KindText = ProblemHistory.CategoryText(x.Category), Reason = ProblemHistory.Advice(x.Category, x.Count),
            Location = x.Detail, When = x.Last, State = Trf("{0} kez", x.Count), Actionable = false, Tag = x
        }).ToList(),
        new[]
        {
            new FindingAction
            {
                Label = Tr("Güvenilirlik İzleyicisi'ni aç"), NeedsSelection = false,
                Run = _ =>
                {
                    try { Process.Start(new ProcessStartInfo("perfmon.exe", "/rel") { UseShellExecute = true }); } catch { }
                    return new FixResult(0, new(), "");
                }
            }
        },
        footer: Tr("Kayıtlar Windows olay günlüklerinden okunur; hiçbir şey değiştirilmez. Sınırlı modda bazı sistem kayıtları görünmeyebilir."),
        whenHeader: "Son kez", kindHeader: "Ne oldu", reasonHeader: "Ne yapmalı", selectable: false, stateHeader: "Kaç kez")
    {
        Extra = BuildTiles,
        SummaryText = items => items.Count == 0
            ? Trf("✓ Son {0} günde kayda geçen bir sorun yok.", Days)
            : Trf("Son {0} günde {1} farklı sorun, toplam {2} olay", Days, items.Count, items.Sum(i => ((ProblemHistory.Problem)i.Tag!).Count))
    };

    private static FrameworkElement? BuildTiles(List<Finding> items)
    {
        if (items.Count == 0) return null;
        var app = Application.Current;
        var wrap = new WrapPanel();
        foreach (var g in items.Select(i => (ProblemHistory.Problem)i.Tag!).GroupBy(p => p.Category).OrderBy(g => g.Key))
        {
            bool serious = g.Key is ProblemHistory.Category.BlueScreen or ProblemHistory.Category.Disk or ProblemHistory.Category.Hardware or ProblemHistory.Category.Shutdown;
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = g.Sum(p => p.Count).ToString(), FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = (Brush)app.FindResource(serious ? "Warn" : "TextPrimary") });
            sp.Children.Add(new TextBlock { Text = ProblemHistory.CategoryText(g.Key), Style = (Style)app.FindResource("Muted") });
            wrap.Children.Add(new Border
            {
                Background = (Brush)app.FindResource("Track"), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 8, 14, 10),
                Margin = new Thickness(0, 0, 10, 0), MinWidth = 120, Child = sp
            });
        }
        // timeline: one row per kind of problem, a dot on each day it happened
        var tl = new DotTimeline { Margin = new Thickness(0, 14, 0, 0), LastDay = DateTime.Today };
        foreach (var g in ProblemHistory.LastEvents.Where(e => e.Time.Date > DateTime.Today.AddDays(-Days)).GroupBy(e => e.Category).OrderByDescending(g => Weight(g.Key)))
        {
            var counts = new int[Days];
            foreach (var e in g) counts[Days - 1 - (int)(DateTime.Today - e.Time.Date).TotalDays]++;
            var color = g.Key switch
            {
                ProblemHistory.Category.BlueScreen or ProblemHistory.Category.Disk or ProblemHistory.Category.Hardware or ProblemHistory.Category.Shutdown => Color.FromRgb(0xF2, 0x5F, 0x5C),
                ProblemHistory.Category.AppCrash or ProblemHistory.Category.AppHang or ProblemHistory.Category.Display => Color.FromRgb(0xF5, 0xB8, 0x3D),
                _ => Color.FromRgb(0x4F, 0x8C, 0xFF)
            };
            tl.Rows.Add((ProblemHistory.CategoryText(g.Key), color, counts));
        }
        var box = new StackPanel { Children = { wrap } };
        if (tl.Rows.Count > 0)
        {
            box.Children.Add(new TextBlock { Text = Tr("ZAMAN ÇİZELGESİ"), Style = (Style)app.FindResource("CardTitle"), Margin = new Thickness(0, 16, 0, 0) });
            box.Children.Add(new TextBlock { Text = Tr("Her nokta o gün yaşanan sorunlar; nokta büyüdükçe sayı artar. Sorunlar belli bir günden sonra başladıysa o gün kurulan bir program ya da güncelleme sebep olabilir."),
                Style = (Style)app.FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            box.Children.Add(tl);
        }
        return new Border { Style = (Style)app.FindResource("Card"), Child = box };
    }

    private static int Weight(ProblemHistory.Category c) => c switch
    {
        ProblemHistory.Category.BlueScreen => 9, ProblemHistory.Category.Disk => 8, ProblemHistory.Category.Shutdown => 7, ProblemHistory.Category.Hardware => 6,
        ProblemHistory.Category.Display => 5, ProblemHistory.Category.AppCrash => 4, ProblemHistory.Category.Service => 3, ProblemHistory.Category.AppHang => 2, _ => 1
    };
}
