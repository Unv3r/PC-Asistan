using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Shortcuts, tasks, services, firewall rules and "Open with" entries pointing at programs that are gone; old network profiles.</summary>
public static class BrokenEntriesPage
{
    public static FindingsView Create() => new(
        Tr("Kırık Kayıtlar"),
        Tr("Silinmiş programları gösteren kısayollar, zamanlanmış görevler, hizmetler, güvenlik duvarı kuralları ve “Birlikte aç” kayıtları; aylardır bağlanmadığın ağların profilleri. Her biri kaldırılmadan önce yedeklenir ve İşlem Geçmişi'nden geri alınabilir."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Seçilenleri kaldır"), Danger = true,
                Confirm = sel => Trf("{0} kayıt kaldırılacak:\n\n{1}\n\nHer biri önce yedeklenir; İşlem Geçmişi'nden geri alınabilir. Devam edilsin mi?",
                    sel.Count, string.Join("\n", sel.Take(12).Select(s => $"•  {s.Name} ({s.KindText})")) + (sel.Count > 12 ? "\n…" : "")),
                Run = sel => BrokenEntries.Remove(sel.Select(s => (BrokenEntries.Item)s.Tag!).ToList())
            }
        },
        footer: Trf("Çıkarılabilir ya da ağ sürücüsündeki hedefler “yok” sayılmaz. Hizmetler varsayılan olarak seçili gelmez; geri alınan bir hizmet yeniden başlatınca geri gelir. Ağ profilleri {0} günden uzun süredir bağlanılmamışsa listelenir; Wi-Fi şifresi yalnızca bu bilgisayarda açılabilecek şekilde yedeklenir.", BrokenEntries.NetworkAgeDays),
        whenHeader: "Son bağlantı", kindHeader: "Tür", reasonHeader: "Gösterdiği yer", stateHeader: "Bulunduğu yer")
    {
        SummaryText = items => items.Count == 0
            ? Tr("✓ Kırık kayıt bulunamadı.")
            : Trf("{0} kayıt · {1} seçili", items.Count, items.Count(i => i.Selected)) + "  ·  " +
              string.Join(", ", items.GroupBy(i => i.KindText).Select(g => $"{g.Count()} {g.Key.ToLower(Loc.Culture)}"))
    };

    private static List<Finding> Scan(Action<string> progress) =>
        BrokenEntries.Scan(progress).Select(i => new Finding
        {
            Name = i.Name, KindText = BrokenEntries.KindText(i.Kind),
            Reason = i.Kind == BrokenEntries.Kind.Network ? Trf("{0} · {1}", i.Target, Fmt.Ago(i.When)) : Trf("Yok: {0}", i.Target),
            Location = i.Kind switch
            {
                BrokenEntries.Kind.Shortcut => i.Key,
                BrokenEntries.Kind.Task => i.Key,
                BrokenEntries.Kind.Service => i.Key,
                _ => i.Where
            },
            When = i.When, NeedsAdmin = i.Machine, Tag = i,
            Selected = i.Kind is not BrokenEntries.Kind.Service && !(i.Kind == BrokenEntries.Kind.Network && (DateTime.Now - (i.When ?? DateTime.Now)).TotalDays < 365),
            State = i.Kind == BrokenEntries.Kind.Shortcut ? i.Where : ""
        }).ToList();
}
