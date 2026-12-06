using System.IO;
using System.Windows;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Shown after a program is uninstalled: what its uninstaller left behind, ready to remove.</summary>
public static class UninstallLeftoversWindow
{
    public static void Show(UninstallLeftovers.Snapshot snap, List<UninstallLeftovers.Hit> firstScan, Window? owner)
    {
        List<UninstallLeftovers.Hit>? cached = firstScan;
        var view = new FindingsView(
            Trf("“{0}” kalıntıları", snap.Name),
            Tr("Programın kendi kaldırıcısı bunları geride bırakmış. Kesin olarak bu programa ait olanlar seçili gelir; kayıt veya belge olabilecek klasörler seçili gelmez. Klasörler Geri Dönüşüm Kutusu'na gider, kayıt defteri anahtarları önce yedeklenir; hepsi İşlem Geçmişi'nden geri alınabilir."),
            progress =>
            {
                var hits = cached ?? UninstallLeftovers.Scan(snap, progress);
                cached = null;
                return hits.Select(ToFinding).ToList();
            },
            new[]
            {
                new FindingAction
                {
                    Label = Tr("Seçilenleri kaldır"), Danger = true,
                    Confirm = sel => Trf("{0} kalıntı kaldırılacak:\n\n{1}\n\nKlasörler Geri Dönüşüm Kutusu'na taşınır, kayıt defteri anahtarları yedeklenir. İşlem Geçmişi'nden geri alınabilir. Devam edilsin mi?",
                        sel.Count, string.Join("\n", sel.Take(12).Select(s => "•  " + s.Location)) + (sel.Count > 12 ? "\n…" : "")),
                    Run = sel => UninstallLeftovers.Remove(sel.Select(s => (UninstallLeftovers.Hit)s.Tag!), snap.Name)
                }
            },
            footer: Sys.IsAdmin
                ? Tr("Yalnızca programın adıyla birebir eşleşen yerlere bakılır; başka bir kurulu programın kullandığı klasör ve anahtarlar listelenmez.")
                : Tr("Program Files, ProgramData ve sistem genelindeki kayıtlarda kalanları silmek için PC Asistan'ı yönetici olarak açman gerekir. Kendi kullanıcı klasörlerindeki kalıntılar şimdi silinebilir."),
            showSize: true, reasonHeader: "Neden", needsAdminNote: false)
        {
            SummaryText = items =>
            {
                if (items.Count == 0) return Tr("✓ Geride bir şey kalmadı.");
                return Trf("{0} kalıntı · {1} · {2} seçili", items.Count, Fmt.Bytes(items.Sum(i => i.Size)), items.Count(i => i.Selected));
            }
        };

        var win = new Window
        {
            Title = Trf("“{0}” kalıntıları", snap.Name) + " — PC Asistan",
            Content = view,
            Width = 1150, Height = 720, MinWidth = 800, MinHeight = 480,
            Owner = owner,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Background = (Brush)Application.Current.FindResource("WindowBg"),
            ShowInTaskbar = owner == null
        };
        if (owner?.Icon != null) win.Icon = owner.Icon;
        win.Show();
    }

    private static Finding ToFinding(UninstallLeftovers.Hit h) => new()
    {
        Name = h.Kind == UninstallLeftovers.Kind.Entry ? h.Entry!.Name : Path.GetFileName(h.Path.TrimEnd('\\')),
        KindText = h.Kind switch
        {
            UninstallLeftovers.Kind.Folder => Tr("Klasör"),
            UninstallLeftovers.Kind.Registry => Tr("Kayıt defteri anahtarı"),
            _ => BrokenEntries.KindText(h.Entry!.Kind)
        },
        Reason = h.Reason,
        Location = h.Kind == UninstallLeftovers.Kind.Registry ? (h.Machine ? @"HKLM\" : @"HKCU\") + h.Path : h.Path,
        Size = h.Size,
        NeedsAdmin = h.Machine,
        Selected = h.Strong,
        Tag = h
    };
}
