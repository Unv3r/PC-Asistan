using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Old driver packages left behind by updates, and records of devices that are no longer connected.</summary>
public static class DriverStorePage
{
    public static FindingsView Create() => new(
        Tr("Sürücü Deposu"),
        Tr("Windows her sürücü güncellemesinde eski paketi de saklar; ekran kartı sürücülerinde bu birkaç GB'a ulaşabilir. Burada kullanılmayan eski paketler ve artık bağlı olmayan aygıtların kayıtları listelenir. Kullanımdaki bir sürücü kaldırılamaz; Windows buna izin vermez."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Seçilenleri kaldır"), Danger = true,
                Confirm = sel =>
                {
                    var pk = sel.Select(s => s.Tag).OfType<DriverStore.Package>().ToList();
                    var gh = sel.Select(s => s.Tag).OfType<DriverStore.Ghost>().ToList();
                    var parts = new List<string>();
                    if (pk.Count > 0) parts.Add(Trf("{0} sürücü paketi ({1}) kaldırılacak. Bu geri alınamaz; gerekirse sürücüyü üreticinin sitesinden yeniden kurabilirsin.", pk.Count, Fmt.Bytes(pk.Sum(p => p.Size))));
                    if (gh.Count > 0) parts.Add(Trf("{0} bağlı olmayan aygıtın kaydı silinecek. Aygıtı yeniden takarsan Windows onu yeniden tanır.", gh.Count));
                    return string.Join("\n\n", parts) + "\n\n" + Tr("Devam edilsin mi?");
                },
                Run = sel =>
                {
                    var a = DriverStore.DeletePackages(sel.Select(s => s.Tag).OfType<DriverStore.Package>());
                    var b = DriverStore.RemoveGhosts(sel.Select(s => s.Tag).OfType<DriverStore.Ghost>());
                    return new FixResult(a.Done + b.Done, a.Errors.Concat(b.Errors).ToList(), string.Join("  ", new[] { a.Message, b.Message }.Where(m => m != null)));
                }
            }
        },
        footer: Tr("Yalnızca aynı sürücünün daha yeni bir sürümü depoda varsa eski paket önceden seçilir. Tek sürümü olan ama şu an kullanılmayan paketler (ör. arada bir taktığın yazıcı ya da telefon) seçilmez. Kaldırmak için yönetici modu gerekir."),
        showSize: true, whenHeader: "Tarih", kindHeader: "Tür", reasonHeader: "Durum", stateHeader: "Paket")
    {
        SummaryText = items =>
        {
            int pk = items.Count(i => i.Tag is DriverStore.Package), gh = items.Count(i => i.Tag is DriverStore.Ghost);
            long sel = items.Where(i => i.Selected).Sum(i => i.Size);
            return Trf("{0} sürücü paketi ({1}) · {2} bağlı olmayan aygıt · seçilenler {3} yer açar",
                pk, Fmt.Bytes(items.Where(i => i.Tag is DriverStore.Package).Sum(i => i.Size)), gh, Fmt.Bytes(sel));
        }
    };

    private static List<Finding> Scan(Action<string> progress)
    {
        var list = new List<Finding>();
        var packages = DriverStore.Packages(progress);
        foreach (var p in packages.OrderBy(p => p.InUse).ThenByDescending(p => p.Size))
        {
            bool old = DriverStore.Superseded(p, packages);
            list.Add(new Finding
            {
                Name = $"{p.Provider} · {p.OriginalName}", KindText = p.Class.Length > 0 ? Trf("Sürücü ({0})", p.Class) : Tr("Sürücü"),
                Reason = p.InUse ? Trf("Kullanımda · sürüm {0}", p.Version) : old ? Trf("Eski sürüm {0}: daha yenisi kurulu", p.Version) : Trf("Şu an hiçbir aygıt kullanmıyor · sürüm {0}", p.Version),
                Location = p.Folder.Length > 0 ? p.Folder : p.Oem, Size = p.Size, When = p.Date,
                Selected = old, Actionable = !p.InUse, NeedsAdmin = true, State = p.Oem, Tag = p
            });
        }

        progress(Tr("Bağlı olmayan aygıtlar aranıyor…"));
        foreach (var g in DriverStore.Ghosts().OrderBy(g => g.Class).ThenBy(g => g.Name))
        {
            list.Add(new Finding
            {
                Name = g.Name.Length > 0 ? g.Name : g.InstanceId, KindText = Tr("Bağlı olmayan aygıt"),
                Reason = g.Class.Length > 0 ? Trf("Şu an bağlı değil · {0}", g.Class) : Tr("Şu an bağlı değil"),
                Location = g.InstanceId, NeedsAdmin = true, Tag = g
            });
        }
        return list;
    }
}
