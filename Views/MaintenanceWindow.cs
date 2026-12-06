using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>
/// One-click maintenance: gathers the safe, undoable fixes from several pages into one list
/// (junk files, broken shortcuts and entries, broken default apps, dead PATH folders) and runs them together.
/// Things that can't be undone or need a judgement call are only suggested, with a link to their page.
/// </summary>
public static class MaintenanceWindow
{
    private record Suggestion(string Text, string Page, string Button);

    private static Window? _open;

    public static void Show(Window? owner)
    {
        if (_open != null) { _open.Activate(); return; }
        var suggestions = new List<Suggestion>();
        var view = new FindingsView(
            Tr("Tek tıkla bakım"),
            Tr("Güvenle yapılabilecek her şey tek listede: gereksiz dosyalar, silinmiş programlardan kalan kırık kısayollar ve kayıtlar, açılamayan dosya türleri ve PATH'teki silinmiş klasörler. Hepsi seçili gelir; istemediğinin işaretini kaldır."),
            progress => Scan(progress, suggestions),
            new[]
            {
                new FindingAction
                {
                    Label = Tr("Bakımı başlat"), Accent = true,
                    Confirm = sel => Trf("Şunlar yapılacak:\n\n{0}\n\nGeçici dosyalar ve önbellekler silinir (programlar gerektikçe yeniden oluşturur). Kısayol, kayıt ve PATH değişiklikleri önce yedeklenir ve İşlem Geçmişi'nden geri alınabilir. Devam edilsin mi?",
                        string.Join("\n", sel.Select(s => "•  " + s.Name + (s.Size > 0 ? $" ({Fmt.Bytes(s.Size)})" : "")))),
                    Run = Run
                }
            },
            footer: Tr("Geri Dönüşüm Kutusu, kopya dosyalar, indirilenler, programlar ve sürücüler gibi geri alınamayan ya da karar gerektiren şeylere dokunulmaz; bunlar yukarıda öneri olarak gösterilir. Pil ve güç ayarları değiştirilmez."),
            showSize: true, kindHeader: "Tür", reasonHeader: "Ne yapılacak")
        {
            SummaryText = items => items.Count == 0
                ? Tr("✓ Her şey yolunda; yapılacak bakım yok.")
                : Trf("{0} iş · {1} boşalacak · {2} seçili", items.Count, Fmt.Bytes(items.Where(i => i.Selected).Sum(i => i.Size)), items.Count(i => i.Selected)),
            Extra = _ => SuggestionsCard(suggestions)
        };

        var win = new Window
        {
            Title = Tr("Tek tıkla bakım") + " — PC Asistan",
            Content = view,
            Width = 1150, Height = 900, MinWidth = 800, MinHeight = 560,
            Owner = owner,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Background = (Brush)Application.Current.FindResource("WindowBg"),
            ShowInTaskbar = owner == null
        };
        if (owner?.Icon != null) win.Icon = owner.Icon;
        win.Closed += (_, _) => _open = null;
        _open = win;
        win.Show();
    }

    // ---------------- Scan ----------------

    private static List<Finding> Scan(Action<string> progress, List<Suggestion> suggestions)
    {
        var list = new List<Finding>();
        var tips = new List<Suggestion>();

        progress(Tr("Gereksiz dosyalar ölçülüyor…"));
        var clean = CleanupService.Analyze();
        foreach (var c in clean.Where(c => c.Safe && c.Available && !c.IsRecycleBin && c.Size > 0).OrderByDescending(c => c.Size))
            list.Add(new Finding
            {
                Name = c.Name, KindText = Tr("Gereksiz dosyalar"), Reason = c.Description, Size = c.Size,
                Location = c.CountText, Selected = true, Tag = c
            });

        progress(Tr("Kırık kısayollar ve kayıtlar aranıyor…"));
        try
        {
            var broken = BrokenEntries.Scan(_ => { })
                .Where(i => i.Kind is not BrokenEntries.Kind.Service and not BrokenEntries.Kind.Network && (!i.Machine || Sys.IsAdmin))
                .ToList();
            if (broken.Count > 0)
                list.Add(new Finding
                {
                    Name = Trf("{0} kırık kısayol ve kayıt", broken.Count), KindText = Tr("Kırık kayıtlar"),
                    Reason = Tr("Silinmiş programları gösteren kısayollar, zamanlanmış görevler, güvenlik duvarı kuralları ve “Birlikte aç” kayıtları. Önce yedeklenir."),
                    Location = string.Join(", ", broken.Select(b => b.Name).Distinct().Take(5)) + (broken.Count > 5 ? "…" : ""),
                    Selected = true, Tag = broken
                });
        }
        catch { }

        progress(Tr("Varsayılan uygulamalar kontrol ediliyor…"));
        try
        {
            var defaults = DefaultApps.Scan().Where(c => c.Broken && c.UserChosen).ToList();
            if (defaults.Count > 0)
                list.Add(new Finding
                {
                    Name = Trf("{0} kırık varsayılan uygulama", defaults.Count), KindText = Tr("Varsayılan uygulamalar"),
                    Reason = Tr("Kaldırılmış bir programa bağlı kalmış dosya türleri sıfırlanır; Windows bir dahaki sefere hangi programla açılacağını sorar."),
                    Location = string.Join(", ", defaults.Select(d => d.Type)), Selected = true, Tag = defaults
                });
        }
        catch { }

        progress(Tr("PATH kontrol ediliyor…"));
        try
        {
            var dead = Env.PathEntries().Where(e => e.Expanded.Length > 0 && (!e.Machine || Sys.IsAdmin) && WinUtil.IsMissing(e.Expanded)).ToList();
            if (dead.Count > 0)
                list.Add(new Finding
                {
                    Name = Trf("PATH'te {0} silinmiş klasör", dead.Count), KindText = Tr("PATH"),
                    Reason = Tr("Artık var olmayan klasörler PATH'ten çıkarılır."),
                    Location = string.Join(", ", dead.Select(d => d.Expanded).Take(3)) + (dead.Count > 3 ? "…" : ""),
                    Selected = true, Tag = dead
                });
        }
        catch { }

        // ---- Suggestions: shown, never done automatically ----
        progress(Tr("Öneriler hazırlanıyor…"));
        var bin = clean.FirstOrDefault(c => c.IsRecycleBin);
        if (bin != null && bin.Size > 500L * 1024 * 1024)
            tips.Add(new(Trf("Geri Dönüşüm Kutusu'nda {0} var. Boşaltmak geri alınamadığı için kendiliğinden yapılmaz.", Fmt.Bytes(bin.Size)), "clean", Tr("Temizlik")));
        var optional = clean.Where(c => !c.Safe && c.Available && c.Size > 200L * 1024 * 1024).ToList();
        if (optional.Count > 0)
            tips.Add(new(Trf("İsteğe bağlı önbellekler {0} tutuyor ({1}). Silinirse yeniden oluşturulurlar ama ilk açılışlar yavaşlayabilir.",
                Fmt.Bytes(optional.Sum(c => c.Size)), string.Join(", ", optional.Select(c => c.Name))), "clean", Tr("Temizlik")));
        if (!Sys.IsAdmin && clean.Any(c => c.Safe && !c.Available))
            tips.Add(new(Tr("Windows Update artıkları ve sistemin geçici dosyaları yalnızca yönetici modunda temizlenebilir."), "", ""));
        try
        {
            var startup = StartupService.Load().Count(s => s.Enabled);
            if (startup >= 6)
                tips.Add(new(Trf("Bilgisayar açılırken {0} program başlıyor. Gerekmeyenleri kapatmak açılışı hızlandırır.", startup), "startup", Tr("Başlangıç")));
        }
        catch { }
        try
        {
            var sys = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            double free = (double)sys.AvailableFreeSpace / sys.TotalSize;
            if (free < 0.15)
                tips.Add(new(Trf("{0} sürücüsünde yalnızca {1} boş yer kaldı (%{2:0}). En çok yer kaplayanları görmek için Depolama Analizi'ne bak.",
                    sys.Name.TrimEnd('\\'), Fmt.Bytes(sys.AvailableFreeSpace), free * 100), "storage", Tr("Depolama Analizi")));
        }
        catch { }

        lock (suggestions) { suggestions.Clear(); suggestions.AddRange(tips); }
        return list;
    }

    // ---------------- Run ----------------

    private static FixResult Run(List<Finding> sel)
    {
        var errors = new List<string>();
        long freed = 0;
        int fixedCount = 0;
        var cleaned = new List<string>();
        foreach (var f in sel)
        {
            try
            {
                switch (f.Tag)
                {
                    case CleanItem c:
                        freed += CleanupService.Clean(c);
                        cleaned.Add(c.Name);
                        break;
                    case List<BrokenEntries.Item> items:
                        var r1 = BrokenEntries.Remove(items);
                        fixedCount += r1.Done; errors.AddRange(r1.Errors);
                        break;
                    case List<DefaultApps.Choice> choices:
                        var r2 = DefaultApps.ResetBroken(choices);
                        fixedCount += r2.Done; errors.AddRange(r2.Errors);
                        break;
                    case List<Env.PathEntry> entries:
                        var r3 = Env.RemoveEntries(entries);
                        fixedCount += r3.Done; errors.AddRange(r3.Errors);
                        break;
                }
            }
            catch (Exception ex) { errors.Add($"{f.Name}: {ex.Message}"); }
        }
        if (cleaned.Count > 0)
            ActionLog.Add(ActionKind.Cleanup, Trf("Bakım: {0} boşaltıldı", Fmt.Bytes(freed)), string.Join(", ", cleaned));
        var msg = fixedCount > 0
            ? Trf("✓ Bakım tamamlandı: {0} boşaltıldı, {1} kayıt düzeltildi (İşlem Geçmişi'nden geri alınabilir).", Fmt.Bytes(freed), fixedCount)
            : Trf("✓ Bakım tamamlandı: {0} boşaltıldı.", Fmt.Bytes(freed));
        return new FixResult(cleaned.Count + fixedCount, errors, msg);
    }

    // ---------------- Suggestions card ----------------

    private static FrameworkElement? SuggestionsCard(List<Suggestion> suggestions)
    {
        List<Suggestion> tips;
        lock (suggestions) tips = suggestions.ToList();
        if (tips.Count == 0) return null;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = Tr("ÖNERİLER (kendiliğinden yapılmaz)"),
            Style = (Style)Application.Current.FindResource("CardTitle")
        });
        foreach (var t in tips)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            if (t.Page.Length > 0)
            {
                var btn = new Button { Content = Trf("{0} sayfasını aç", t.Button), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                var page = t.Page;
                btn.Click += (_, _) =>
                {
                    if (Application.Current.MainWindow is MainWindow mw) mw.Open(page);
                    _open?.Close();
                };
                DockPanel.SetDock(btn, Dock.Right);
                row.Children.Add(btn);
            }
            row.Children.Add(new TextBlock
            {
                Text = "•  " + t.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.FindResource("TextPrimary")
            });
            panel.Children.Add(row);
        }
        return new Border { Style = (Style)Application.Current.FindResource("Card"), Child = panel };
    }
}
