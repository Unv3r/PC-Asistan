using System.Diagnostics;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Which apps send the most notifications, with a switch to silence them.</summary>
public static class NotificationsPage
{
    public static FindingsView Create() => new(
        Tr("Bildirimler"),
        Tr("En çok bildirim gönderen uygulamalar ve tek tıkla susturma. Sayılar şu an Bildirim Merkezi'nde duran bildirimlerdir; temizlenen ya da süresi dolanlar sayılmaz. Bildirimi kapatılan uygulama çalışmaya devam eder, yalnızca ekrana bir şey çıkaramaz."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Bildirimlerini kapat"), Danger = true,
                Run = sel => Notifications.SetEnabled(sel.Select(s => (Notifications.App)s.Tag!), false)
            },
            new FindingAction
            {
                Label = Tr("Bildirimlerini aç"),
                Run = sel => Notifications.SetEnabled(sel.Select(s => (Notifications.App)s.Tag!), true)
            },
            new FindingAction
            {
                Label = Tr("Bildirim ayarları"), NeedsSelection = false,
                Run = _ => { Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true }); return new FixResult(0, new()); }
            }
        },
        footer: Tr("Değişiklik hemen geçerli olur ve İşlem Geçmişi'nden geri alınabilir. Windows'un kendi güvenlik ve sistem bildirimleri listelenmez."),
        whenHeader: "Son bildirim", reasonHeader: "Durum", kindHeader: "Bekleyen", showLocation: false, needsAdminNote: false)
    {
        SummaryText = items =>
        {
            int total = items.Sum(i => (i.Tag as Notifications.App)?.Count ?? 0);
            int off = items.Count(i => i.Tag is Notifications.App a && !a.Enabled);
            return Trf("{0} uygulama · Bildirim Merkezi'nde {1} bildirim · {2} uygulama susturulmuş", items.Count, total, off);
        }
    };

    private static List<Finding> Scan(Action<string> progress)
    {
        progress(Tr("Bildirimler okunuyor…"));
        return Notifications.Scan()
            .OrderByDescending(a => a.Count).ThenBy(a => a.Name)
            .Select(a => new Finding
            {
                Name = a.Name,
                KindText = a.Count > 0 ? Trf("{0} bildirim", a.Count) : "–",
                Reason = a.Enabled ? Tr("Açık") : Tr("Kapalı (susturulmuş)"),
                When = a.Last,
                Tag = a
            }).ToList();
    }
}
