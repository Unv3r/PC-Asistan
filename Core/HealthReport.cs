using System.IO;
using System.Text.Json;

namespace PCAsistan.Core;

/// <summary>Something worth doing this week, with the page that does it.</summary>
public record HealthTip(string Text, string Page, int Weight);

/// <summary>One area of the weekly report. Score is null when there is no data for it yet.</summary>
public record HealthArea(string Key, string Icon, string Title, int? Score, string Summary, List<string> Facts, string Page);

/// <summary>Scores of one week, kept to show the change over time.</summary>
public class WeekScore
{
    public DateTime Week { get; set; }
    public int Overall { get; set; }
    public Dictionary<string, int> Areas { get; set; } = new();
}

public record HealthResult(DateTime From, DateTime To, int Overall, List<HealthArea> Areas, List<HealthTip> Tips, WeekScore? Previous, List<WeekScore> History);

/// <summary>
/// Weekly health report: speed, storage, hardware, security, stability and internet over the last 7 days,
/// each as a score out of 100, compared with the week before, with the few things worth doing.
/// </summary>
public static class HealthReport
{
    public static readonly (string key, string title)[] AreaNames =
    {
        ("speed", "Hız"), ("storage", "Depolama"), ("hardware", "Donanım"), ("security", "Güvenlik"), ("stability", "Kararlılık"), ("network", "İnternet")
    };

    private static string FilePath => Path.Combine(History.Dir, "health-weeks.json");

    /// <summary>Monday of the week a day is in.</summary>
    public static DateTime WeekStart(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public static List<WeekScore> LoadWeeks()
    {
        try { return JsonSerializer.Deserialize<List<WeekScore>>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }

    private static void SaveWeek(WeekScore w)
    {
        try
        {
            var list = LoadWeeks().Where(x => x.Week != w.Week && x.Week >= DateTime.Today.AddDays(-400)).Append(w).OrderBy(x => x.Week).ToList();
            Directory.CreateDirectory(History.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(list));
        }
        catch { }
    }

    private static int Clamp(double v) => (int)Math.Round(Math.Clamp(v, 0, 100));

    public static HealthResult Build(Action<string>? progress)
    {
        var to = DateTime.Now;
        var from = to.AddDays(-7);
        var areas = new List<HealthArea>();
        var tips = new List<HealthTip>();
        void Step(string s) => progress?.Invoke(s);
        void Safe(Action a) { try { a(); } catch (Exception ex) { CrashLog.Write("health", ex); } }

        List<PerfMinute> perf = new();
        Safe(() => perf = PerfService.Minutes(from, to));

        // ---- Speed ----
        Step(Tr("Performans kaydı okunuyor…"));
        Safe(() =>
        {
            var facts = new List<string>();
            if (perf.Count < 60)
            {
                areas.Add(new("speed", "", Tr("Hız"), null, Tr("Henüz yeterli performans kaydı yok."), facts, "perfhist"));
                return;
            }
            double heavyPct = perf.Count(m => m.Heavy) * 100.0 / perf.Count;
            var struggles = PerfService.Struggles(perf).Where(s => (s.End - s.Start).TotalMinutes >= 2).ToList();
            double avg = perf.Average(m => m.Cpu);
            double score = 100 - Math.Min(40, heavyPct * 4) - Math.Min(30, struggles.Count * 2.5);
            facts.Add(Trf("Ortalama işlemci yükü %{0:0}, bellek %{1:0}", avg, perf.Average(m => m.Ram)));
            facts.Add(Trf("Zorlandığı süre: zamanın %{0:0.#}'i", heavyPct));
            facts.Add(struggles.Count > 0 ? Trf("{0} kez uzun süre zorlandı", struggles.Count) : Tr("Uzun süre zorlandığı bir an yok"));
            var culprit = struggles.GroupBy(s => s.Culprit.Split(" (")[0]).Where(g => g.Key != "–").OrderByDescending(g => g.Count()).FirstOrDefault();
            if (culprit != null && culprit.Count() >= 3)
            {
                facts.Add(Trf("En çok yük bindiren: {0}", culprit.Key));
                tips.Add(new(Trf("{0} bu hafta {1} kez bilgisayarı yordu: gerekmiyorsa kapat ya da başlangıçtan çıkar.", culprit.Key, culprit.Count()), "perfhist", 30 + culprit.Count()));
            }
            double upDays = Environment.TickCount64 / 86_400_000.0;
            if (upDays >= 7)
            {
                score -= 5;
                tips.Add(new(Trf("Bilgisayar {0:0} gündür yeniden başlatılmadı: yeniden başlatmak hızı toparlar.", upDays), "slow", 20));
            }
            areas.Add(new("speed", "", Tr("Hız"), Clamp(score),
                heavyPct < 2 && struggles.Count == 0 ? Tr("Bilgisayar bu hafta rahat çalıştı.") : heavyPct < 8 ? Tr("Ara sıra zorlandı.") : Tr("Sık sık zorlandı."), facts, "perfhist"));
        });

        // ---- Storage ----
        Step(Tr("Diskler okunuyor…"));
        Safe(() =>
        {
            var facts = new List<string>();
            var vols = SystemInfo.Volumes();
            var sys = vols.FirstOrDefault(v => v.Name.StartsWith(Path.GetPathRoot(Environment.SystemDirectory)?[..1] ?? "C", StringComparison.OrdinalIgnoreCase)) ?? vols.FirstOrDefault();
            if (sys == null) return;
            double score = 100;
            foreach (var v in vols)
            {
                double pen = Math.Max(0, v.Percent - 70) * 2.5 * (v == sys ? 1 : 0.4);
                score -= pen;
                var t = SpaceService.Trend(v);
                string pace = t.Days >= 3 && Math.Abs(t.GbPerDay) >= 0.05 ? (t.GbPerDay > 0 ? Trf(", günde {0:0.#} GB doluyor", t.GbPerDay) : Trf(", günde {0:0.#} GB boşalıyor", -t.GbPerDay)) : "";
                facts.Add(Trf("{0}: %{1:0} dolu, {2} boş", v.Title, v.Percent, Fmt.Bytes(v.Free)) + pace);
                if (t.FullOn is DateTime full && (full - DateTime.Today).TotalDays <= 30)
                {
                    score -= 15;
                    tips.Add(new(Trf("{0} bu hızla {1:0} gün içinde dolacak.", v.Title, Math.Max(0, (full - DateTime.Today).TotalDays)), "space", 45));
                }
                else if (v.Percent >= 85)
                    tips.Add(new(Trf("{0} %{1:0} dolu: güvenli temizlikle yer aç.", v.Title, v.Percent), "space", v == sys ? 40 : 15));
            }
            areas.Add(new("storage", "", Tr("Depolama"), Clamp(score),
                sys.Percent < 75 ? Tr("Yeterince boş alan var.") : sys.Percent < 90 ? Tr("Sistem sürücüsü dolmaya başladı.") : Tr("Sistem sürücüsü neredeyse dolu."), facts, "space"));
        });

        // ---- Hardware ----
        Step(Tr("Donanım sağlığı okunuyor…"));
        Safe(() =>
        {
            var facts = new List<string>();
            double score = 100;
            foreach (var d in HwHealthService.Disks())
            {
                if (d.State == HopState.Bad) { score -= 40; tips.Add(new(Trf("{0} diskinde sorun var: önemli dosyalarını yedekle.", d.Name), "hwhealth", 60)); }
                else if (d.State == HopState.Warn) { score -= 15; tips.Add(new(Trf("{0} diski için uyarı var.", d.Name), "hwhealth", 35)); }
                facts.Add(Trf("{0}: ", d.Name) + (d.State switch { HopState.Ok => Tr("sağlıklı"), HopState.Warn => Tr("dikkat"), HopState.Bad => Tr("sorunlu"), _ => Tr("bilinmiyor") })
                    + (d.Wear is double w ? Trf(", ömrünün %{0:0}'i kullanıldı", w) : ""));
            }
            var e = HwHealthService.Events(7);
            score -= Math.Min(30, e.BlueScreens * 15) + Math.Min(15, e.Shutdowns * 5) + Math.Min(15, e.Whea * 3) + Math.Min(20, e.DiskErrors * 5) + Math.Min(10, e.DisplayResets * 2);
            if (e.BlueScreens > 0) tips.Add(new(Trf("Bu hafta {0} mavi ekran oldu: sürücüleri güncelle.", e.BlueScreens), "problems", 50));
            if (e.Shutdowns > 0) tips.Add(new(Trf("Bu hafta {0} kez beklenmedik kapanma oldu.", e.Shutdowns), "problems", 25));
            int errs = e.BlueScreens + e.Shutdowns + e.Whea + e.DiskErrors + e.DisplayResets;
            facts.Add(errs == 0 ? Tr("Donanım hatası kaydı yok") : Trf("{0} donanım sorunu kaydı", errs));
            var devs = HwHealthService.Devices();
            if (devs.Count > 0)
            {
                score -= Math.Min(15, devs.Count * 5);
                facts.Add(Trf("{0} aygıt çalışmıyor", devs.Count));
                tips.Add(new(Trf("{0} aygıt çalışmıyor: {1}.", devs.Count, devs[0].Name), "hwhealth", 25));
            }
            if (HwHealthService.Battery() is BatterySummary b)
            {
                facts.Add(Trf("Pil kapasitesi %{0:0}", b.Health));
                if (b.Health < 60) score -= 15; else if (b.Health < 80) score -= 5;
            }
            var temps = perf.Where(m => m.Temp != null).ToList();
            if (temps.Count > 30)
            {
                double hotPct = temps.Count(m => m.Temp >= 90) * 100.0 / temps.Count;
                facts.Add(Trf("Ortalama sıcaklık {0:0} °C, en yüksek {1:0} °C", temps.Average(m => m.Temp!.Value), temps.Max(m => m.Temp!.Value)));
                score -= Math.Min(20, hotPct * 2);
                if (hotPct >= 5) tips.Add(new(Trf("İşlemci zamanın %{0:0}'inde 90 °C'nin üstündeydi: havalandırmayı temizle.", hotPct), "sensors", 30));
            }
            areas.Add(new("hardware", "", Tr("Donanım"), Clamp(score),
                score >= 90 ? Tr("Donanım sağlıklı.") : score >= 70 ? Tr("Göz kulak olunacak birkaç şey var.") : Tr("Donanımda sorun var."), facts, "hwhealth"));
        });

        // ---- Security ----
        Step(Tr("Güvenlik denetleniyor…"));
        Safe(() =>
        {
            var checks = SecurityService.Checks();
            int bad = checks.Count(c => c.Level == 2), warn = checks.Count(c => c.Level == 1);
            var facts = checks.Where(c => c.Level is 1 or 2).Select(c => $"{c.Title}: {c.Detail}").ToList();
            if (facts.Count == 0) facts.Add(Tr("Bütün korumalar açık"));
            foreach (var c in checks.Where(c => c.Level == 2)) tips.Add(new(Trf("{0}: {1}", c.Title, c.Detail), "security", 55));
            areas.Add(new("security", "", Tr("Güvenlik"), Clamp(100 - 25 * bad - 8 * warn),
                bad > 0 ? Tr("Kapalı bir koruma var.") : warn > 0 ? Tr("Korumalar açık; birkaç öneri var.") : Tr("Korumalar açık."), facts, "security"));
        });

        // ---- Stability ----
        Step(Tr("Sorun kayıtları okunuyor…"));
        Safe(() =>
        {
            var probs = ProblemHistory.Scan(7);
            int Cnt(ProblemHistory.Category c) => probs.Where(p => p.Category == c).Sum(p => p.Count);
            int crash = Cnt(ProblemHistory.Category.AppCrash), hang = Cnt(ProblemHistory.Category.AppHang),
                svc = Cnt(ProblemHistory.Category.Service), upd = Cnt(ProblemHistory.Category.Update);
            double score = 100 - Math.Min(30, crash * 3) - Math.Min(20, hang * 2) - Math.Min(10, svc) - Math.Min(20, upd * 2);
            var facts = new List<string>
            {
                Trf("{0} program çökmesi, {1} donma", crash, hang),
                upd > 0 ? Trf("{0} güncelleme kurulamadı", upd) : Tr("Bütün güncellemeler kuruldu")
            };
            // PC Asistan's own crashes are recorded in crash.log for fixing; advising the user to reinstall it would be odd
            var worst = probs.Where(p => p.Category is ProblemHistory.Category.AppCrash or ProblemHistory.Category.AppHang && !p.Subject.StartsWith("PCAsistan", StringComparison.OrdinalIgnoreCase))
                .GroupBy(p => p.Subject).Select(g => (name: g.Key, n: g.Sum(p => p.Count))).OrderByDescending(x => x.n).FirstOrDefault();
            if (worst.n >= 3)
            {
                facts.Add(Trf("En sorunlu program: {0} ({1} kez)", worst.name, worst.n));
                tips.Add(new(Trf("{0} bu hafta {1} kez çöktü ya da dondu: güncelle ya da yeniden kur.", worst.name, worst.n), "problems", 30 + worst.n));
            }
            if (upd >= 3) tips.Add(new(Trf("Bu hafta {0} güncelleme kurulamadı: Windows Onarımı'ndan Windows Update'i sıfırla.", upd), "winrepair", 40));
            areas.Add(new("stability", "", Tr("Kararlılık"), Clamp(score),
                score >= 90 ? Tr("Programlar ve Windows sorunsuz çalıştı.") : score >= 70 ? Tr("Birkaç çökme ya da başarısız güncelleme var.") : Tr("Sık çökme ya da güncelleme sorunu var."), facts, "problems"));
        });

        // ---- Network ----
        Step(Tr("Bağlantı kaydı okunuyor…"));
        Safe(() =>
        {
            var facts = new List<string>();
            var mins = NetQualityService.Minutes(from, to);
            if (mins.Count < 60)
            {
                areas.Add(new("network", "", Tr("İnternet"), null, Tr("Henüz yeterli bağlantı kaydı yok."), facts, "nethist"));
                return;
            }
            int sent = mins.Sum(m => m.Sent), lost = mins.Sum(m => m.Lost);
            double loss = sent == 0 ? 0 : lost * 100.0 / sent;
            var outs = NetQualityService.Outages(from).Where(o => o.Cause != OutageCause.NoConnection && o.Seconds >= 10).ToList();
            var withPing = mins.Where(m => m.AvgMs > 0).ToList();
            double ping = withPing.Count == 0 ? 0 : withPing.Average(m => m.AvgMs);
            double score = 100 - Math.Min(40, loss * 10) - Math.Min(30, outs.Count * 3) - (ping > 100 ? 10 : 0);
            facts.Add(Trf("Paket kaybı %{0:0.##}, ortalama gecikme {1:0} ms", loss, ping));
            facts.Add(outs.Count == 0 ? Tr("Kesinti yok") : Trf("{0} kesinti, toplam {1}", outs.Count, outs.Sum(o => o.Seconds) < 3600 ? Trf("{0:0} dk", outs.Sum(o => o.Seconds) / 60) : Trf("{0:0.#} saat", outs.Sum(o => o.Seconds) / 3600)));
            int prov = outs.Count(o => o.Cause == OutageCause.Provider), home = outs.Count(o => o.Cause == OutageCause.HomeNetwork);
            if (prov >= 3) tips.Add(new(Trf("İnternet bu hafta {0} kez operatör kaynaklı kesildi: kayıtla operatöre başvurabilirsin.", prov), "nethist", 25));
            if (home >= 3) tips.Add(new(Trf("Wi-Fi / modem bağlantısı bu hafta {0} kez koptu.", home), "netfix", 25));
            areas.Add(new("network", "", Tr("İnternet"), Clamp(score),
                score >= 90 ? Tr("Bağlantı bu hafta sağlamdı.") : score >= 70 ? Tr("Ara sıra kesinti ya da kayıp oldu.") : Tr("Bağlantı sık sık sorun çıkardı."), facts, "nethist"));
        });

        var scored = areas.Where(a => a.Score != null).ToList();
        int overall = scored.Count == 0 ? 0 : (int)Math.Round(scored.Average(a => a.Score!.Value));
        var week = WeekStart(to);
        var cur = new WeekScore { Week = week, Overall = overall, Areas = scored.ToDictionary(a => a.Key, a => a.Score!.Value) };
        if (scored.Count > 0) SaveWeek(cur);
        var hist = LoadWeeks();
        var prev = hist.Where(w => w.Week < week).OrderByDescending(w => w.Week).FirstOrDefault();
        var order = AreaNames.Select(a => a.key).ToList();
        areas = areas.OrderBy(a => order.IndexOf(a.Key)).ToList();
        return new HealthResult(from, to, overall, areas, tips.OrderByDescending(t => t.Weight).Take(3).ToList(), prev, hist);
    }
}
