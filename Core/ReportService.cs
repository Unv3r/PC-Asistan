using System.IO;
using System.Net;
using System.Text;

namespace PCAsistan.Core;

public class ReportOptions
{
    public bool System = true, Storage = true, Cleanup = true, Programs = true, Startup = true,
                Games = true, Ai = true, Battery = true, History = true;
}

/// <summary>Bilgisayarın durumunu tek bir HTML dosyasında özetler.</summary>
public static class ReportService
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Tr("PC Asistan Raporları"));

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    public static string Build(ReportOptions o, Action<string> progress)
    {
        var sb = new StringBuilder();
        var now = DateTime.Now;
        sb.Append($$$"""
<!DOCTYPE html><html lang="tr"><head><meta charset="utf-8"><title>PC Asistan Raporu · {{{now:dd.MM.yyyy HH:mm}}}</title>
<style>
:root{--bg:#14161c;--card:#1d2029;--line:#2c303c;--text:#e8eaf0;--muted:#9aa0ae;--accent:#4f8cff;--good:#3dd68c;--warn:#f5b83d;--bad:#ff5d6c}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:14px/1.5 "Segoe UI",system-ui,sans-serif}
main{max-width:1100px;margin:0 auto;padding:32px 24px 64px}
h1{font-size:28px;margin:0 0 4px}h2{font-size:17px;margin:0 0 12px;color:var(--text)}
.sub{color:var(--muted);margin-bottom:24px}
section{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:18px 20px;margin:0 0 16px}
table{width:100%;border-collapse:collapse}td,th{padding:6px 8px;border-bottom:1px solid var(--line);text-align:left;vertical-align:top}
th{color:var(--muted);font-weight:600;font-size:12px;text-transform:uppercase;letter-spacing:.04em}
td.n,th.n{text-align:right;white-space:nowrap}
.kv td:first-child{color:var(--muted);width:220px}
.bar{height:8px;background:#2c303c;border-radius:4px;overflow:hidden;min-width:120px}.bar>i{display:block;height:100%;border-radius:4px}
.tiles{display:grid;grid-template-columns:repeat(auto-fit,minmax(200px,1fr));gap:12px;margin-bottom:16px}
.tile{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:14px 16px}
.tile b{display:block;font-size:24px;margin-top:4px}.tile span{color:var(--muted);font-size:12px;text-transform:uppercase;letter-spacing:.04em}
.good{color:var(--good)}.warn{color:var(--warn)}.bad{color:var(--bad)}.muted{color:var(--muted)}
.dot{display:inline-block;width:10px;height:10px;border-radius:50%;margin-right:6px;vertical-align:middle}
@media print{body{background:#fff;color:#000}section,.tile{background:#fff;border-color:#ccc}.muted,th{color:#555}}
</style></head><body><main>
<h1>PC Asistan Raporu</h1>
<div class="sub">{{{H(Environment.MachineName)}}} · {{{now.ToString("dd MMMM yyyy, HH:mm", Loc.Culture)}}}</div>
""");

        var vols = SystemInfo.Volumes();
        var tiles = new List<(string, string, string)>();
        long free = vols.Sum(v => v.Free), total = vols.Sum(v => v.Total);
        tiles.Add((Tr("Boş alan"), Fmt.Bytes(free), Trf("{0} sürücüde, toplam {1}", vols.Count, Fmt.Bytes(total))));

        // ---- Sistem ----
        HardwareSnapshot? hw = null;
        if (o.System)
        {
            progress(Tr("Sistem bilgileri okunuyor…"));
            hw = SystemInfo.Load();
            var (tr, av) = SystemInfo.Memory();
            tiles.Add((Tr("Bellek"), Trf("%{0:0}", (tr - av) * 100.0 / Math.Max(1, tr)), Trf("{0} / {1} kullanımda", Fmt.Bytes(tr - av), Fmt.Bytes(tr))));
        }

        BatteryReport? bat = null;
        if (o.Battery)
        {
            progress(Tr("Pil raporu hazırlanıyor…"));
            try { bat = BatteryService.Load(); } catch { }
            if (bat is { HasBattery: true }) tiles.Add((Tr("Pil sağlığı"), Trf("%{0:0}", bat.HealthPercent), Trf("{0} şarj döngüsü", bat.Cycles)));
        }

        List<CleanItem>? clean = null;
        if (o.Cleanup)
        {
            progress(Tr("Temizlenebilir alan hesaplanıyor…"));
            try { clean = CleanupService.Analyze(); } catch { }
            if (clean != null) tiles.Add((Tr("Temizlenebilir"), Fmt.Bytes(clean.Where(c => c.Available).Sum(c => c.Size)), Tr("geçici dosyalar ve önbellekler")));
        }

        sb.Append("<div class=\"tiles\">");
        foreach (var (k, v, n) in tiles) sb.Append($"<div class=\"tile\"><span>{H(k)}</span><b>{H(v)}</b><div class=\"muted\">{H(n)}</div></div>");
        sb.Append("</div>");

        if (hw != null)
        {
            sb.Append("<section><h2>Sistem</h2><table class=\"kv\">");
            foreach (var r in hw.Rows) sb.Append($"<tr><td>{H(r.Key)}</td><td>{H(r.Value)}</td></tr>");
            sb.Append("</table>");
            if (hw.Disks.Count > 0)
            {
                sb.Append(Tr("<h2 style=\"margin-top:18px\">Fiziksel diskler</h2><table><tr><th>Disk</th><th>Tür</th><th>Boyut</th><th>Sağlık</th></tr>"));
                foreach (var d in hw.Disks) sb.Append($"<tr><td>{H(d.Name)}</td><td>{H(d.Type)}</td><td>{H(d.Size)}</td><td style=\"color:{d.HealthColor}\">{H(d.Health)}</td></tr>");
                sb.Append("</table>");
            }
            sb.Append("</section>");
        }

        // ---- Sürücüler ----
        sb.Append(Tr("<section><h2>Sürücüler</h2><table><tr><th>Sürücü</th><th>Doluluk</th><th class=\"n\">Kullanılan</th><th class=\"n\">Boş</th><th class=\"n\">Toplam</th></tr>"));
        foreach (var v in vols)
            sb.Append($"<tr><td>{H(v.Title)}</td><td><div class=\"bar\"><i style=\"width:{v.Percent:0}%;background:{v.BarColor}\"></i></div> <span class=\"muted\">%{v.Percent:0}</span></td>" +
                      $"<td class=\"n\">{Fmt.Bytes(v.Used)}</td><td class=\"n\">{Fmt.Bytes(v.Free)}</td><td class=\"n\">{Fmt.Bytes(v.Total)}</td></tr>");
        sb.Append("</table></section>");

        // ---- Depolama analizi ----
        if (o.Storage && ScanStore.Last is { } scan)
        {
            sb.Append(Trf("<section><h2>Depolama analizi · {0}</h2><p class=\"muted\">{1:dd.MM.yyyy HH:mm} taraması · {2} · {3:N0} dosya</p>", H(scan.Root), scan.ScannedAt, Fmt.Bytes(scan.TotalSize), scan.FileCount));
            sb.Append(Tr("<table><tr><th>Dosya türü</th><th class=\"n\">Boyut</th><th>Oran</th><th class=\"n\">Dosya</th></tr>"));
            foreach (var c in scan.Categories)
                sb.Append($"<tr><td><span class=\"dot\" style=\"background:{c.Color}\"></span>{H(c.Name)}</td><td class=\"n\">{c.SizeText}</td>" +
                          $"<td><div class=\"bar\"><i style=\"width:{c.Percent:0.#}%;background:{c.Color}\"></i></div></td><td class=\"n\">{c.Count:N0}</td></tr>");
            sb.Append(Tr("</table><h2 style=\"margin-top:18px\">En büyük klasörler</h2><table><tr><th>Klasör</th><th class=\"n\">Boyut</th></tr>"));
            foreach (var d in TopFolders(scan.Tree, 15))
                sb.Append($"<tr><td>{H(d.FullPath)}</td><td class=\"n\">{Fmt.Bytes(d.Size)}</td></tr>");
            sb.Append(Tr("</table><h2 style=\"margin-top:18px\">En büyük dosyalar</h2><table><tr><th>Dosya</th><th class=\"n\">Boyut</th><th>Son kullanım</th></tr>"));
            foreach (var f in scan.BigFiles.OrderByDescending(f => f.Size).Take(20))
                sb.Append($"<tr><td>{H(f.Path)}</td><td class=\"n\">{f.SizeText}</td><td>{H(f.LastUsedText)}</td></tr>");
            sb.Append("</table></section>");
        }

        // ---- Temizlik ----
        if (clean != null)
        {
            sb.Append(Tr("<section><h2>Temizlenebilir alan</h2><table><tr><th>Öğe</th><th>Grup</th><th class=\"n\">Boyut</th><th>Not</th></tr>"));
            foreach (var c in clean.Where(c => c.Size > 0).OrderByDescending(c => c.Size))
                sb.Append($"<tr><td>{H(c.Name)}</td><td class=\"muted\">{H(c.Group)}</td><td class=\"n\">{c.SizeText}</td><td class=\"muted\">{(c.Safe ? "" : Tr("Dikkatli ol"))} {H(c.AdminNote)}</td></tr>");
            sb.Append("</table></section>");
        }

        // ---- Programlar ----
        if (o.Programs)
        {
            progress(Tr("Programlar inceleniyor…"));
            try
            {
                var progs = ProgramsService.Load();
                ProgramsService.FillUsage(progs);
                var unused = progs.Where(p => p.LastUsed is DateTime d && (now - d).TotalDays > 180).OrderBy(p => p.LastUsed).ToList();
                sb.Append(Trf("<section><h2>Uzun süredir kullanılmayan programlar</h2><p class=\"muted\">{0} kurulu programdan {1} tanesi 6 aydan uzun süredir açılmamış görünüyor.</p>", progs.Count, unused.Count));
                if (unused.Count > 0)
                {
                    sb.Append(Tr("<table><tr><th>Program</th><th>Yayıncı</th><th>Son kullanım</th><th class=\"n\">Boyut</th></tr>"));
                    foreach (var p in unused.Take(60))
                        sb.Append($"<tr><td>{H(p.Name)}</td><td class=\"muted\">{H(p.Publisher)}</td><td>{H(p.LastUsedText)}</td><td class=\"n\">{p.SizeText}</td></tr>");
                    sb.Append("</table>");
                }
                sb.Append("</section>");
            }
            catch { }
        }

        if (o.Startup)
        {
            progress(Tr("Başlangıç programları okunuyor…"));
            try
            {
                var st = StartupService.Load().Where(s => s.Enabled).ToList();
                sb.Append(Trf("<section><h2>Windows ile başlayan programlar ({0})</h2><table><tr><th>Ad</th><th>Yayıncı</th><th>Komut</th></tr>", st.Count));
                foreach (var s in st) sb.Append($"<tr><td>{H(s.Name)}</td><td class=\"muted\">{H(s.Publisher)}</td><td class=\"muted\">{H(s.Command)}</td></tr>");
                sb.Append("</table></section>");
            }
            catch { }
        }

        if (o.Games)
        {
            progress(Tr("Oyunlar aranıyor…"));
            try
            {
                var games = GamesService.Find();
                GamesService.Fill(games, CancellationToken.None);
                if (games.Count > 0)
                {
                    sb.Append(Trf("<section><h2>Oyunlar ({0} · {1})</h2><table><tr><th>Oyun</th><th>Mağaza</th><th>Son oynanma</th><th class=\"n\">Boyut</th></tr>", games.Count, Fmt.Bytes(games.Sum(g => g.Size))));
                    foreach (var g in games.OrderByDescending(g => g.Size))
                        sb.Append($"<tr><td>{H(g.Name)}</td><td class=\"muted\">{H(g.Store)}</td><td>{H(Fmt.Ago(g.LastPlayed))}</td><td class=\"n\">{Fmt.Bytes(g.Size)}</td></tr>");
                    sb.Append("</table></section>");
                }
            }
            catch { }
        }

        if (o.Ai)
        {
            progress(Tr("Yapay zekâ modelleri ve sanal diskler aranıyor…"));
            try
            {
                var models = AiModelService.Find(CancellationToken.None);
                if (models.Count > 0)
                {
                    sb.Append(Trf("<section><h2>Yapay zekâ modelleri ({0} · {1})</h2><table><tr><th>Model</th><th>Kaynak</th><th class=\"n\">Boyut</th></tr>", models.Count, Fmt.Bytes(models.Sum(m => m.Size))));
                    foreach (var m in models.OrderByDescending(m => m.Size))
                        sb.Append($"<tr><td>{H(m.Name)}</td><td class=\"muted\">{H(m.Source)}</td><td class=\"n\">{m.SizeText}</td></tr>");
                    sb.Append("</table></section>");
                }
                var vds = VirtualDiskService.Find();
                if (vds.Count > 0)
                {
                    sb.Append("<section><h2>Sanal diskler (WSL / Docker)</h2><table><tr><th>Dosya</th><th>Sahibi</th><th class=\"n\">Boyut</th></tr>");
                    foreach (var v in vds) sb.Append($"<tr><td>{H(v.Path)}</td><td class=\"muted\">{H(v.Owner)}</td><td class=\"n\">{Fmt.Bytes(v.Size)}</td></tr>");
                    sb.Append("</table></section>");
                }
            }
            catch { }
        }

        if (bat is { HasBattery: true })
        {
            sb.Append($"<section><h2>Pil</h2><table class=\"kv\">" +
                      $"<tr><td>Pil</td><td>{H(bat.Manufacturer)} {H(bat.Name)} · {H(bat.Chemistry)}</td></tr>" +
                      Trf("<tr><td>Sağlık</td><td class=\"{0}\">%{1:0}</td></tr>", (bat.HealthPercent >= 80 ? "good" : bat.HealthPercent >= 60 ? "warn" : "bad"), bat.HealthPercent) +
                      $"<tr><td>Kapasite</td><td>{bat.Full / 1000.0:0.#} Wh (orijinal {bat.Design / 1000.0:0.#} Wh)</td></tr>" +
                      Trf("<tr><td>Şarj döngüsü</td><td>{0}</td></tr></table></section>", bat.Cycles));
        }

        if (o.History)
        {
            var log = ActionLog.Load().OrderByDescending(a => a.Time).Take(50).ToList();
            if (log.Count > 0)
            {
                sb.Append(Tr("<section><h2>Son işlemler</h2><table><tr><th>Zaman</th><th>İşlem</th><th>Durum</th></tr>"));
                foreach (var a in log) sb.Append($"<tr><td class=\"muted\" style=\"white-space:nowrap\">{a.TimeText}</td><td>{H(a.Title)}</td><td class=\"muted\">{H(a.StateText)}</td></tr>");
                sb.Append("</table></section>");
            }
        }

        sb.Append(Tr("<p class=\"muted\">PC Asistan tarafından oluşturuldu.</p></main></body></html>"));

        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, Trf("PC Raporu {0:yyyy-MM-dd HHmm}.html", now));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        return path;
    }

    private static IEnumerable<DirNode> TopFolders(DirNode root, int count)
    {
        // Büyük ama "yaprak gibi" davranan klasörleri bul: çocuklarından hiçbiri kendisinin %60'ından büyük değilse
        var result = new List<DirNode>();
        void Walk(DirNode n, int depth)
        {
            if (depth > 6) return;
            var big = n.Children.FirstOrDefault(c => c.Size > n.Size * 0.6);
            if (depth > 0 && (big == null || n.Size < 1L << 30)) { result.Add(n); return; }
            foreach (var c in n.Children.OrderByDescending(c => c.Size).Take(8)) Walk(c, depth + 1);
        }
        Walk(root, 0);
        return result.OrderByDescending(n => n.Size).Take(count);
    }
}
