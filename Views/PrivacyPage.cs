using System.Diagnostics;
using System.IO;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Which apps used the camera, microphone, location and screen capture, and when.</summary>
public static class PrivacyPage
{
    public static FindingsView Create() => new(
        Tr("Uygulama İzinleri"),
        Tr("Kamerayı, mikrofonu, konumu ve ekran görüntüsü almayı hangi uygulamaların kullandığı ve en son ne zaman. Windows bunu kaydeder ama Ayarlar'da yalnızca bir kısmını gösterir. Şu an kullananlar en üstte."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Erişimini kapat"), Danger = true,
                Confirm = sel => Trf("{0} izin kapatılacak:\n\n{1}\n\nUygulama bir dahaki sefere izin isteyebilir. İşlem Geçmişi'nden geri açılabilir. Devam edilsin mi?",
                    sel.Count(s => s.Tag is Privacy.Use u && u.Packaged && u.Allowed),
                    string.Join("\n", sel.Where(s => s.Tag is Privacy.Use u && u.Packaged && u.Allowed).Take(12).Select(s => $"•  {s.Name} — {s.KindText}"))),
                Run = sel =>
                {
                    var uses = sel.Select(s => (Privacy.Use)s.Tag!).ToList();
                    var r = Privacy.Deny(uses);
                    var forgot = Privacy.ForgetRemoved(uses);
                    var errors = r.Errors.Concat(forgot.Errors).ToList();
                    if (uses.Any(u => !u.Packaged && File.Exists(u.AppId)))
                        errors.Add(Tr("Masaüstü programlarının erişimi tek tek kapatılamaz; Windows yalnızca hepsini birden kapatmaya izin verir (Ayarlar > Gizlilik)."));
                    return new FixResult(r.Done + forgot.Done, errors);
                }
            },
            new FindingAction
            {
                Label = Tr("Windows ayarlarını aç"), NeedsSelection = false,
                Run = sel =>
                {
                    var cap = (sel.FirstOrDefault()?.Tag as Privacy.Use)?.Capability ?? "webcam";
                    var uri = Privacy.Capabilities.FirstOrDefault(c => c.key == cap).settings ?? "ms-settings:privacy";
                    Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                    return new FixResult(0, new());
                }
            }
        },
        footer: Tr("Store uygulamalarının izni buradan kapatılabilir. Masaüstü programları (Chrome, Zoom, Discord gibi) için Windows yalnızca toplu bir anahtar sunar; onların kaydı bilgi amaçlıdır. Kaldırılmış programların kayıtları seçilip silinebilir."),
        whenHeader: "Son kullanım", reasonHeader: "Durum", kindHeader: "İzin", needsAdminNote: false)
    {
        SummaryText = items =>
        {
            int now = items.Count(i => i.Tag is Privacy.Use u && u.InUse);
            int week = items.Count(i => i.Tag is Privacy.Use u && u.Last > DateTime.Now.AddDays(-7));
            return items.Count == 0 ? Tr("✓ Hiçbir uygulama bu izinleri kullanmamış.")
                : Trf("{0} kayıt · son 7 günde {1} · şu an kullanan {2}", items.Count, week, now);
        }
    };

    private static List<Finding> Scan(Action<string> progress)
    {
        progress(Tr("İzin kayıtları okunuyor…"));
        return Privacy.Scan()
            .OrderByDescending(u => u.InUse).ThenByDescending(u => u.Last ?? DateTime.MinValue)
            .Select(u =>
            {
                bool removed = !u.Packaged && !File.Exists(u.AppId);
                string reason = u.InUse ? Tr("Şu an kullanıyor")
                    : !u.Allowed ? Tr("İzin kapalı")
                    : removed && Privacy.Updated(u.AppId) ? Tr("Eski sürümün kaydı (program güncellenmiş)")
                    : removed ? Tr("Program kaldırılmış; eski kayıt")
                    : u.Last == null ? Tr("İzinli, hiç kullanmadı")
                    : u.Packaged ? Tr("İzinli") : Tr("Masaüstü programı");
                return new Finding
                {
                    Name = u.Name, KindText = Privacy.Label(u.Capability), Reason = reason, Location = u.AppId, When = u.Last,
                    Actionable = (u.Packaged && u.Allowed) || removed, Selected = removed, NeedsAdmin = removed && u.Machine, Tag = u
                };
            }).ToList();
    }
}
