using System.Diagnostics;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Old user profiles: folders left by deleted accounts, earlier Windows installs or setup.</summary>
public static class UserProfilesPage
{
    public static FindingsView Create() => new(
        Tr("Eski Kullanıcı Profilleri"),
        Tr("C:\\Users altındaki her klasör bir kullanıcı profilidir. Silinmiş hesaplardan, eski Windows kurulumlarından veya kurulum sırasında açılan geçici hesaplardan kalan profiller çoğu zaman birkaç GB tutar ve hiçbir yerde görünmez."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Seçilenleri sil"), Danger = true,
                Confirm = sel => Trf("{0} profil silinecek ({1}):\n\n{2}\n\nSilinmiş hesapların profilleri Windows'un kendi yöntemiyle KALICI olarak silinir; geri alınamaz. Sahipsiz klasörler Geri Dönüşüm Kutusu'na gider (çok büyükse kutuya sığmayıp kalıcı silinebilir). İçlerindeki belgelere ihtiyacın varsa önce kopyala. Devam edilsin mi?",
                    sel.Count, Fmt.Bytes(sel.Sum(s => s.Size)), string.Join("\n", sel.Take(10).Select(s => "•  " + s.Location))),
                Run = sel => UserProfiles.Remove(sel.Select(s => (UserProfiles.Profile)s.Tag!))
            },
            new FindingAction
            {
                Label = Tr("Hesapları yönet"), NeedsSelection = false,
                Run = _ => { Process.Start(new ProcessStartInfo("ms-settings:otherusers") { UseShellExecute = true }); return new FixResult(0, new()); }
            }
        },
        footer: Tr("Hâlâ var olan hesapların profilleri yalnızca bilgi için listelenir; bir hesabı ve profilini silmek için “Hesapları yönet”e bas. Başka kullanıcıların klasörlerinin boyutu yalnızca yönetici modunda tam ölçülür."),
        showSize: true, whenHeader: "Son kullanım", reasonHeader: "Durum", kindHeader: "Hesap", stateHeader: "Klasör")
    {
        SummaryText = items =>
        {
            var old = items.Where(i => i.Actionable).ToList();
            return old.Count == 0 ? Trf("✓ Eski profil yok · {0} profil", items.Count)
                : Trf("{0} eski profil · {1}", old.Count, Fmt.Bytes(old.Sum(i => i.Size)));
        }
    };

    private static List<Finding> Scan(Action<string> progress) =>
        UserProfiles.Scan(progress)
            .OrderByDescending(p => p.Kind is UserProfiles.Kind.DeletedAccount or UserProfiles.Kind.Orphan).ThenByDescending(p => p.Size)
            .Select(p =>
            {
                bool old = p.Kind is UserProfiles.Kind.DeletedAccount or UserProfiles.Kind.Orphan && !p.Loaded;
                string reason = p.Kind switch
                {
                    UserProfiles.Kind.Current => Tr("Şu an kullandığın hesap"),
                    UserProfiles.Kind.Active => p.Loaded ? Tr("Hesap var, şu an oturumu açık") : Tr("Hesap var"),
                    UserProfiles.Kind.DeletedAccount => p.Sid.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
                        ? Tr("Hesabı silinmiş; yedek (.bak) profil kaydı") : Tr("Hesabı silinmiş; profil geride kalmış"),
                    UserProfiles.Kind.Orphan => Tr("Hiçbir hesaba bağlı değil (sahipsiz klasör)"),
                    _ => Tr("Hesap doğrulanamadı (iş/okul hesabı olabilir)")
                };
                return new Finding
                {
                    Name = System.IO.Path.GetFileName(p.Path), KindText = p.Account.Length > 0 ? p.Account : "–", Reason = reason,
                    Location = p.Path, Size = p.Size, When = p.LastUsed, State = p.Loaded ? Tr("açık") : "",
                    Actionable = old, Selected = old && p.Kind == UserProfiles.Kind.DeletedAccount, NeedsAdmin = true, Tag = p
                };
            }).ToList();
}
