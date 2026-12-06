using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>PATH and environment variables: dead folders, duplicates, and which copy of a command actually runs.</summary>
public static class EnvPage
{
    private static readonly HashSet<string> SkipVars = new(StringComparer.OrdinalIgnoreCase)
    {
        "Path", "PATHEXT", "TEMP", "TMP", "ComSpec", "windir", "OS", "PROCESSOR_ARCHITECTURE", "PROCESSOR_IDENTIFIER",
        "PROCESSOR_LEVEL", "PROCESSOR_REVISION", "NUMBER_OF_PROCESSORS", "USERNAME", "DriverData", "PSModulePath",
        "OneDrive", "OneDriveConsumer", "OneDriveCommercial"
    };

    public static FindingsView Create() => new(
        Tr("PATH ve Ortam Değişkenleri"),
        Tr("Komut satırında bir program adı yazınca Windows onu PATH'teki klasörlerde sırayla arar. Silinmiş klasörler, tekrar eden girişler ve aynı komutun birden fazla kopyası burada görünür. Her değişiklik İşlem Geçmişi'nden geri alınabilir."),
        Scan,
        new[]
        {
            new FindingAction
            {
                Label = Tr("Seçilenleri kaldır"), Danger = true,
                Confirm = sel => Trf("{0} kayıt kaldırılacak:\n\n{1}\n\nEski değerler saklanır; İşlem Geçmişi'nden geri alınabilir. Açık komut satırı pencereleri değişikliği ancak yeniden açılınca görür. Devam edilsin mi?",
                    sel.Count, string.Join("\n", sel.Take(12).Select(s => "•  " + s.Name)) + (sel.Count > 12 ? "\n…" : "")),
                Run = sel =>
                {
                    var paths = Env.RemoveEntries(sel.Select(s => s.Tag).OfType<Env.PathEntry>());
                    var vars = Env.DeleteVariables(sel.Where(s => s.Tag is ValueTuple<bool, string>).Select(s => ((bool, string))s.Tag!));
                    return new FixResult(paths.Done + vars.Done, paths.Errors.Concat(vars.Errors).ToList());
                }
            }
        },
        footer: Tr("Sıra önemlidir: önce sistem PATH'i, sonra kullanıcı PATH'i aranır ve komutu ilk bulan klasör kazanır. “Sürücü takılı değil” satırları çıkarılabilir diskteki klasörlerdir; disk takılınca yeniden çalışırlar."),
        reasonHeader: "Durum", kindHeader: "Nerede", stateHeader: "Sıra")
    {
        Extra = BuildExtra,
        SummaryText = items =>
        {
            int bad = items.Count(i => i.Reason != Tr("Sorun yok"));
            return bad == 0 ? Trf("✓ {0} PATH girişinin hepsi sağlam.", items.Count) : Trf("{0} kayıttan {1} tanesi dikkat istiyor", items.Count, bad);
        }
    };

    private static List<Finding> Scan(Action<string> progress)
    {
        progress(Tr("PATH okunuyor…"));
        var list = new List<Finding>();
        var seen = new Dictionary<string, Env.PathEntry>();
        foreach (var e in Env.PathEntries())
        {
            string reason; bool select = false;
            var where = e.Machine ? Tr("Sistem PATH") : Tr("Kullanıcı PATH");
            if (e.Raw.Trim().Length == 0) { reason = Tr("Boş giriş (;;)"); select = true; }
            else
            {
                var norm = Env.Normalize(e.Expanded);
                if (seen.TryGetValue(norm, out var first))
                {
                    reason = Trf("Tekrar: aynı klasör {0} içinde zaten var", first.Machine ? Tr("sistem PATH'i") : Tr("kullanıcı PATH'i"));
                    select = true;
                }
                else
                {
                    seen[norm] = e;
                    if (WinUtil.IsMissing(e.Expanded)) { reason = Tr("Klasör yok (silinmiş)"); select = true; }
                    else if (Path.IsPathRooted(e.Expanded) && !Directory.Exists(e.Expanded)) reason = Tr("Sürücü takılı değil");
                    else reason = Tr("Sorun yok");
                }
            }
            list.Add(new Finding
            {
                Name = e.Expanded.Length > 0 ? e.Expanded : Tr("(boş)"), KindText = where, Reason = reason,
                Location = e.Raw != e.Expanded ? e.Raw : "", Selected = select, Tag = e, NeedsAdmin = e.Machine,
                State = $"#{e.Index + 1}"
            });
        }

        progress(Tr("Ortam değişkenleri kontrol ediliyor…"));
        foreach (var machine in new[] { false, true })
        {
            foreach (var (name, raw) in Env.All(machine))
            {
                if (SkipVars.Contains(name)) continue;
                var parts = raw.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(Env.Expand).ToList();
                if (parts.Count == 0 || !parts.All(p => Path.IsPathRooted(p) && p.Length > 3)) continue;
                if (!parts.All(WinUtil.IsMissing)) continue;
                list.Add(new Finding
                {
                    Name = name, KindText = machine ? Tr("Sistem değişkeni") : Tr("Kullanıcı değişkeni"),
                    Reason = Trf("Gösterdiği yer yok: {0}", string.Join("; ", parts.Take(2))), Location = raw,
                    Tag = (machine, name), NeedsAdmin = machine
                });
            }
        }
        // Problems first; PATH order stays visible in the last column (#n)
        return list.OrderBy(f => f.Reason == Tr("Sorun yok") ? 1 : 0).ToList();
    }

    private static FrameworkElement BuildExtra(List<Finding> items)
    {
        var panel = new StackPanel();
        var muted = (Style)Application.Current.FindResource("Muted");
        var primary = (Brush)Application.Current.FindResource("TextPrimary");
        var warn = (Brush)Application.Current.FindResource("Warn");

        int userLen = (Env.GetRaw(false, "Path") ?? "").Length, sysLen = (Env.GetRaw(true, "Path") ?? "").Length;
        var len = new TextBlock { Style = muted, TextWrapping = TextWrapping.Wrap };
        len.Inlines.Add(new Run(Trf("Uzunluk: sistem PATH {0}, kullanıcı PATH {1} karakter.", sysLen, userLen)));
        if (sysLen > 2047 || userLen > 2047)
            len.Inlines.Add(new Run(" " + Tr("2047 karakteri aşan PATH, Windows'un kendi düzenleyicisinde kesilebilir; bazı eski kurulum programları da onu bozabilir.")) { Foreground = warn });
        panel.Children.Add(len);

        var shadows = Env.Shadowed();
        if (shadows.Count > 0)
        {
            panel.Children.Add(new TextBlock { Text = Tr("BİRDEN FAZLA KOPYASI OLAN KOMUTLAR"), Style = (Style)Application.Current.FindResource("CardTitle"), Margin = new Thickness(0, 12, 0, 4) });
            panel.Children.Add(new TextBlock { Text = Tr("Komutu yazınca ilk satırdaki çalışır; diğerleri gizli kalır. Yanlış sürüm çalışıyorsa doğru klasörü PATH'te üste taşı ya da gereksiz kopyayı kaldır."), Style = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var (cmd, files) in shadows)
            {
                var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2), FontSize = 12 };
                tb.Inlines.Add(new Run(cmd) { FontWeight = FontWeights.SemiBold, Foreground = primary, FontFamily = new FontFamily("Consolas") });
                for (int i = 0; i < files.Count; i++)
                {
                    tb.Inlines.Add(new LineBreak());
                    var note = files[i].Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ? "  " + Tr("(Microsoft Store kısayolu: gerçek program değil, Store'u açar)") : "";
                    tb.Inlines.Add(new Run($"   {(i == 0 ? "▶" : "·")} {files[i]}{note}") { Foreground = i == 0 ? primary : (Brush)Application.Current.FindResource("TextSecondary"), FontFamily = new FontFamily("Consolas") });
                }
                panel.Children.Add(tb);
            }
        }
        return new Border { Style = (Style)Application.Current.FindResource("Card"), Child = panel };
    }
}
