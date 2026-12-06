using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Browser extensions across Chrome, Edge, Brave, Vivaldi and Firefox, with what each is allowed to do.</summary>
public static class ExtensionsPage
{
    public static FindingsView Create() => new(
        Tr("Tarayıcı Eklentileri"),
        Tr("Tüm tarayıcılardaki eklentiler tek listede: neye erişebildikleri, açık olup olmadıkları ve nereden kuruldukları. Tüm sitelerdeki verileri okuyabilen eklentiler şifreleri ve oturumları görebilir; tanımadığın ya da kullanmadığın eklentileri kaldır."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Tarayıcıda göster"), Accent = true,
                Run = sel =>
                {
                    var errors = new List<string>();
                    int opened = 0;
                    // One page per browser is enough; the extension page highlights the selected one
                    foreach (var g in sel.Select(s => (BrowserExtensions.Ext)s.Tag!).GroupBy(e => e.Browser + "|" + e.Profile))
                    {
                        var e = g.First();
                        if (BrowserExtensions.Open(e)) opened++;
                        else errors.Add(Trf("{0} bulunamadı; eklentiyi tarayıcının eklenti sayfasından kaldır.", e.Browser));
                    }
                    return new FixResult(opened, errors, opened > 0 ? Tr("Eklenti sayfası tarayıcıda açıldı; oradan kapatabilir veya kaldırabilirsin.") : null);
                }
            }
        },
        footer: Tr("Eklentiler tarayıcının kendi sayfasından kaldırılır; dosyalarını elle silmek tarayıcının onları bozuk sayıp yeniden indirmesine yol açar. Firefox'ta sayfa açılınca listeden eklentiyi bul. Risk düzeyi eklentinin istediği izinlere göre hesaplanır; yüksek risk kötü niyet demek değildir ama dikkat gerektirir."),
        whenHeader: "Kuruldu", reasonHeader: "Neye erişebilir", kindHeader: "Tarayıcı", needsAdminNote: false, stateHeader: "Risk")
    {
        SummaryText = items =>
        {
            if (items.Count == 0) return Tr("Eklenti bulunamadı.");
            int high = items.Count(i => i.Tag is BrowserExtensions.Ext e && e.Level == BrowserExtensions.Risk.High);
            int off = items.Count(i => i.Tag is BrowserExtensions.Ext e && !e.Enabled);
            return Trf("{0} eklenti · {1} yüksek riskli · {2} kapalı ama kurulu", items.Count, high, off);
        }
    };

    private static List<Finding> Scan(Action<string> progress) =>
        BrowserExtensions.Scan(progress)
            .OrderByDescending(e => e.Level).ThenBy(e => e.Browser).ThenBy(e => e.Name)
            .Select(e =>
            {
                var risk = e.Level switch
                {
                    BrowserExtensions.Risk.High => Tr("Yüksek risk"),
                    BrowserExtensions.Risk.Medium => Tr("Orta risk"),
                    _ => Tr("Düşük risk")
                };
                var flags = new List<string> { risk };
                if (!e.Enabled) flags.Add(Tr("kapalı"));
                if (!e.FromStore) flags.Add(Tr("mağaza dışından"));
                return new Finding
                {
                    Name = e.Name,
                    KindText = e.Profile is "Default" or "" ? e.Browser : $"{e.Browser} · {e.Profile}",
                    Reason = e.Powers.Count == 0 ? Tr("Özel izin istemiyor") : string.Join(" · ", e.Powers),
                    Location = e.Folder,
                    When = e.Installed,
                    State = string.Join(", ", flags),
                    Tag = e
                };
            }).ToList();
}
