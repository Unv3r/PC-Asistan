using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Right-click menu entries added by programs: see, switch off, remove broken ones.</summary>
public static class ContextMenuPage
{
    public static FindingsView Create() => new(
        Tr("Sağ Tık Menüsü"),
        Tr("Programların dosya ve klasörlerin sağ tık menüsüne eklediği öğeler. Kaldırılmış programlardan kalanlar ya da hiç kullanmadıkların menüyü kalabalıklaştırır ve yavaşlatır. Kapatmak hiçbir şey silmez; istediğin zaman yeniden açabilirsin."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Seçilenleri kapat"),
                Run = sel => ContextMenus.SetEnabled(sel.Select(s => (ContextMenus.Entry)s.Tag!), enable: false) with { Message = Tr("✓ Kapatıldı. Değişiklik yeni açılan pencerelerde görünür; hemen görmek için “Gezgini yeniden başlat”a bas.") }
            },
            new FindingAction
            {
                Label = Tr("Seçilenleri aç"),
                Run = sel => ContextMenus.SetEnabled(sel.Select(s => (ContextMenus.Entry)s.Tag!), enable: true)
            },
            new FindingAction
            {
                Label = Tr("Bozukları sil"), Danger = true,
                Confirm = sel => sel.Any(s => ((ContextMenus.Entry)s.Tag!).Broken)
                    ? Trf("Seçilenlerden {0} bozuk öğe silinecek (bozuk olmayanlara dokunulmaz). Her biri önce .reg dosyasına yedeklenir. Devam edilsin mi?", sel.Count(s => ((ContextMenus.Entry)s.Tag!).Broken))
                    : null,
                Run = sel => sel.Any(s => ((ContextMenus.Entry)s.Tag!).Broken)
                    ? ContextMenus.DeleteBroken(sel.Select(s => (ContextMenus.Entry)s.Tag!))
                    : new FixResult(0, new() { Tr("Seçilenlerin hiçbiri bozuk değil. Bozuk olmayanları silmek yerine kapatabilirsin.") })
            },
            new FindingAction
            {
                Label = Tr("Gezgini yeniden başlat"), NeedsSelection = false,
                Run = _ => { TweakService.RestartExplorer(); return new FixResult(0, new(), Tr("✓ Dosya Gezgini yeniden başlatıldı.")); }
            }
        },
        footer: Tr("Windows 11'de bu öğeler “Daha fazla seçenek göster” altındaki klasik menüde görünür. Windows'un kendi öğeleri listelenmez. Eklenti satırlarını kapatmak için yönetici modu gerekir."),
        kindHeader: "Tür", reasonHeader: "Nerede görünür", stateHeader: "Durum")
    {
        SummaryText = items =>
        {
            if (items.Count == 0) return Tr("Programların eklediği bir sağ tık öğesi yok.");
            int broken = items.Count(i => ((ContextMenus.Entry)i.Tag!).Broken), off = items.Count(i => ((ContextMenus.Entry)i.Tag!).Disabled);
            return Trf("{0} öğe · {1} bozuk · {2} kapalı · {3} seçili", items.Count, broken, off, items.Count(i => i.Selected));
        }
    };

    private static List<Finding> Scan(Action<string> progress)
    {
        progress(Tr("Sağ tık menüsü kayıtları okunuyor…"));
        return ContextMenus.Scan()
            .OrderByDescending(e => e.Broken).ThenBy(e => e.Display)
            .Select(e => new Finding
            {
                Name = e.Display,
                KindText = e.Kind == ContextMenus.Kind.Command ? Tr("Komut") : Tr("Eklenti"),
                Reason = ContextMenus.RootLabel(e.Root),
                Location = e.Target,
                State = e.Broken ? Tr("Bozuk: dosyası yok") : e.Disabled ? Tr("Kapalı") : Tr("Açık"),
                Selected = e.Broken,
                NeedsAdmin = ContextMenus.NeedsAdmin(e),
                Tag = e
            }).ToList();
    }
}
