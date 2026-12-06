using System.Diagnostics;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Default apps for common file types and links: what opens them, broken choices, and changes since the last check.</summary>
public static class DefaultAppsPage
{
    public static FindingsView Create() => new(
        Tr("Varsayılan Uygulamalar"),
        Tr("PDF'ler, resimler, videolar ve bağlantılar hangi programla açılıyor? Bazı kurulum programları varsayılanları sessizce değiştirir; kaldırılan programlar da arkalarında hiçbir şeyle açılamayan dosya türleri bırakır. Son taramadan beri değişenler işaretlenir."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Kırık seçimi sıfırla"), Danger = true,
                Confirm = sel => Trf("{0} dosya türünün varsayılanı sıfırlanacak. Bir dahaki sefere Windows hangi programla açılacağını sorar. İşlem Geçmişi'nden geri alınabilir. Devam edilsin mi?", sel.Count),
                Run = sel => DefaultApps.ResetBroken(sel.Select(s => (DefaultApps.Choice)s.Tag!))
            },
            new FindingAction
            {
                Label = Tr("Varsayılanları değiştir"), NeedsSelection = false,
                Run = sel =>
                {
                    // Windows doesn't let programs set defaults; the Settings page is the only way
                    var c = sel.FirstOrDefault()?.Tag as DefaultApps.Choice;
                    var uri = c == null ? "ms-settings:defaultapps" : $"ms-settings:defaultapps?registeredAppUser={Uri.EscapeDataString(c.Type)}";
                    try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
                    catch { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
                    return new FixResult(0, new());
                }
            }
        },
        footer: Tr("Windows, programların varsayılanları kendi başına değiştirmesine izin vermez; değiştirmek için Ayarlar açılır. “Senin seçimin değil” satırlarını sen hiç seçmedin; kurulan program kendini atamış. Değişiklik takibi bu sayfanın ilk açılışından itibaren çalışır."),
        reasonHeader: "Açan program", kindHeader: "Tür", stateHeader: "Durum", needsAdminNote: false)
    {
        SummaryText = items =>
        {
            int broken = items.Count(i => i.Tag is DefaultApps.Choice c && c.Broken);
            int changed = items.Count(i => i.Tag is DefaultApps.Choice c && c.ChangedFrom != null);
            return broken == 0 && changed == 0 ? Trf("✓ {0} dosya türü ve bağlantı kontrol edildi; sorun yok.", items.Count)
                : Trf("{0} kırık · {1} son taramadan beri değişmiş", broken, changed);
        }
    };

    private static List<Finding> Scan(Action<string> progress)
    {
        progress(Tr("Varsayılan uygulamalar okunuyor…"));
        return DefaultApps.Scan()
            .OrderByDescending(c => c.Broken).ThenByDescending(c => c.ChangedFrom != null).ThenBy(c => c.Protocol).ThenBy(c => c.Type)
            .Select(c => new Finding
            {
                Name = c.Protocol ? c.Type + "://" : c.Type,
                KindText = c.Protocol ? Tr("Bağlantı") : Tr("Dosya türü"),
                Reason = c.App,
                Location = c.Exe,
                State = c.Broken ? Tr("Kırık: program yok")
                    : c.ChangedFrom != null ? Trf("Değişti (önce: {0})", c.ChangedFrom)
                    : c.UserChosen ? "" : Tr("Senin seçimin değil (kurulumda atanmış)"),
                Actionable = c.Broken && c.UserChosen, Selected = c.Broken && c.UserChosen, Tag = c
            }).ToList();
    }
}
