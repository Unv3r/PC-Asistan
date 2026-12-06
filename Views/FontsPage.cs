using System.Diagnostics;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Fonts programs added over the years: broken registrations, duplicates and loose files. Windows' own fonts are left alone.</summary>
public static class FontsPage
{
    private static Fonts.Result? _last;

    public static FindingsView Create() => new(
        Tr("Yazı Tipleri"),
        Tr("Office, Adobe ve oyunlar gibi programlar yıllar içinde yüzlerce yazı tipi kurar. Fazlası yazı tipi listelerini uzatır ve bazı programların açılışını yavaşlatır. Kırık kayıtlar, aynı yazı tipinin kopyaları ve hiçbir yere kayıtlı olmayan dosyalar burada. Windows'un kendi yazı tipleri hiç listelenmez."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Seçilenleri kaldır"), Danger = true,
                Confirm = sel => Trf("{0} yazı tipi kaldırılacak. Dosyalar yedek klasörüne taşınır; İşlem Geçmişi'nden geri alınabilir. Bu yazı tipini kullanan belgeler başka bir yazı tipiyle görünür. Devam edilsin mi?", sel.Count),
                Run = sel => Fonts.Remove(sel.Select(s => (Fonts.Font)s.Tag!))
            },
            new FindingAction
            {
                Label = Tr("Yazı tipleri klasörü"), NeedsSelection = false,
                Run = _ => { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Fonts.SystemDir}\"") { UseShellExecute = true }); return new FixResult(0, new()); }
            }
        },
        footer: Tr("Kırık kayıtlar ve kopyalar önceden seçili gelir. Sonradan yüklenen yazı tiplerini yalnızca kullanmadığından eminsen kaldır. Tüm kullanıcılar için kurulmuş yazı tiplerini kaldırmak yönetici modu gerektirir."),
        showSize: true, whenHeader: "Eklenme", reasonHeader: "Durum", kindHeader: "Tür")
    {
        SummaryText = items =>
        {
            if (_last == null) return "";
            int problems = items.Count(i => i.Tag is Fonts.Font f && f.Kind is Fonts.Kind.Broken or Fonts.Kind.Duplicate or Fonts.Kind.Unregistered);
            int added = items.Count(i => i.Tag is Fonts.Font f && f.Kind == Fonts.Kind.Added);
            return Trf("{0} yazı tipi kayıtlı · {1} Windows'un kendi · {2} sonradan yüklenmiş · {3} sorunlu", _last.Total, _last.WindowsOwn, added, problems);
        }
    };

    private static List<Finding> Scan(Action<string> progress)
    {
        _last = Fonts.Scan(progress);
        return _last.Fonts
            .OrderBy(f => f.Kind).ThenBy(f => f.Name)
            .Select(f => new Finding
            {
                Name = f.Name,
                KindText = f.Kind switch
                {
                    Fonts.Kind.Broken => Tr("Kırık kayıt"),
                    Fonts.Kind.Duplicate => Tr("Kopya"),
                    Fonts.Kind.Unregistered => Tr("Kayıtsız dosya"),
                    _ => Tr("Sonradan yüklenmiş")
                },
                Reason = f.Kind switch
                {
                    Fonts.Kind.Broken => Tr("Kayıtlı ama dosyası yok"),
                    Fonts.Kind.Duplicate => Trf("“{0}” ile aynı dosya", f.DuplicateOf),
                    Fonts.Kind.Unregistered => Tr("Yazı tipi klasöründe duruyor ama kullanılmıyor"),
                    _ => f.Machine ? Tr("Tüm kullanıcılar için") : Tr("Yalnızca bu kullanıcı için")
                },
                Location = f.File, Size = f.Size, When = f.Added, NeedsAdmin = f.Machine,
                Selected = f.Kind is Fonts.Kind.Broken or Fonts.Kind.Duplicate, Tag = f
            }).ToList();
    }
}
