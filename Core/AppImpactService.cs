using System.IO;

namespace PCAsistan.Core;

/// <summary>What one installed program costs the computer: space, load, startup, use, crashes; and what to do about it.</summary>
public class AppImpact
{
    public InstalledProgram Program { get; init; } = new();
    public string Name => Program.Name;
    public string Publisher => Program.Publisher;
    public long Size { get; set; }
    public DateTime? LastUsed { get; set; }
    /// <summary>Minutes in the foreground over the last 7 days (screen time).</summary>
    public double UseMinutes { get; set; }
    /// <summary>Minutes over the last 7 days it was the program using the most processor, while the processor was busy.</summary>
    public int LoadMinutes { get; set; }
    public double LoadAvg { get; set; }
    public long MemPeak { get; set; }
    public List<StartupEntry> Startup { get; } = new();
    public int Crashes { get; set; }
    public string Advice { get; set; } = "";
    /// <summary>startup, uninstall, update, load or empty.</summary>
    public string AdviceKind { get; set; } = "";
    public int Weight { get; set; }

    public bool StartupOn => Startup.Any(s => s.Enabled);
    public string SizeText => Size > 0 ? Fmt.Bytes(Size) : "–";
    public string LastUsedText => LastUsed is DateTime t ? (t > DateTime.Now.AddDays(-1) ? Tr("Bugün") : Fmt.Ago(t)) : Tr("Bilinmiyor");
    public double LastUsedSort => LastUsed is DateTime t ? (DateTime.Now - t).TotalDays : 99999;
    public string UseText => UseMinutes >= 60 ? Trf("{0:0.#} saat", UseMinutes / 60) : UseMinutes >= 1 ? Trf("{0:0} dk", UseMinutes) : "–";
    public string LoadText => LoadMinutes == 0 ? "–" : (LoadMinutes >= 60 ? Trf("{0:0.#} saat", LoadMinutes / 60.0) : Trf("{0} dk", LoadMinutes)) + Trf(" · %{0:0}", LoadAvg);
    public string StartupText => Startup.Count == 0 ? "–" : StartupOn ? Tr("Açılışta başlıyor") : Tr("Kapalı");
    public string CrashText => Crashes == 0 ? "–" : Crashes.ToString();
}

public static class AppImpactService
{
    private static string Exe(string path) => Path.GetFileNameWithoutExtension(path).ToLowerInvariant();

    public static List<AppImpact> Load(Action<string>? progress = null)
    {
        progress?.Invoke(Tr("Kurulu programlar okunuyor…"));
        var programs = ProgramsService.Load();
        ProgramsService.FillUsage(programs);

        progress?.Invoke(Tr("Programların dosyaları eşleştiriliyor…"));
        var exeOf = new Dictionary<InstalledProgram, HashSet<string>>();
        Parallel.ForEach(programs, new ParallelOptions { MaxDegreeOfParallelism = 4 }, p =>
        {
            var set = ProgramsService.CandidateExes(p.DisplayIcon, p.InstallLocation).Select(Exe).ToHashSet();
            lock (exeOf) exeOf[p] = set;
        });
        // exe name → program (the program with the fewest exes wins a shared name, it is the more specific one)
        var byExe = new Dictionary<string, InstalledProgram>();
        foreach (var (p, set) in exeOf.OrderByDescending(x => x.Value.Count))
            foreach (var e in set) byExe[e] = p;
        var dirs = programs.Where(p => p.InstallLocation.Length > 3).Select(p => (dir: p.InstallLocation.TrimEnd('\\') + "\\", p)).OrderByDescending(x => x.dir.Length).ToList();

        InstalledProgram? Find(string? pathOrName)
        {
            if (string.IsNullOrWhiteSpace(pathOrName)) return null;
            if (pathOrName.Contains('\\'))
            {
                var hit = dirs.FirstOrDefault(d => pathOrName.StartsWith(d.dir, StringComparison.OrdinalIgnoreCase)).p;
                if (hit != null) return hit;
            }
            return byExe.GetValueOrDefault(Exe(pathOrName));
        }

        var res = programs.ToDictionary(p => p, p => new AppImpact { Program = p, Size = p.Size, LastUsed = p.LastUsed });

        progress?.Invoke(Tr("Kullanım ve yük kayıtları okunuyor…"));
        try
        {
            foreach (var day in ScreenTimeService.LoadRange(DateTime.Today.AddDays(-6), DateTime.Today))
                foreach (var (name, sec) in day.Apps)
                    if (Find(day.Paths.GetValueOrDefault(name) ?? name) is InstalledProgram p)
                    {
                        res[p].UseMinutes += sec / 60.0;
                        if (res[p].LastUsed is not DateTime lu || lu < day.Date) res[p].LastUsed = day.Date.AddHours(12) > DateTime.Now ? DateTime.Now : day.Date.AddHours(12);
                    }
        }
        catch { }
        try
        {
            foreach (var m in PerfService.Minutes(DateTime.Now.AddDays(-7), DateTime.Now))
            {
                if (m.Cpu >= 50 && m.TopCpuPct >= 15 && Find(m.TopCpu) is InstalledProgram p)
                {
                    var a = res[p];
                    a.LoadAvg = (a.LoadAvg * a.LoadMinutes + m.TopCpuPct) / (a.LoadMinutes + 1);
                    a.LoadMinutes++;
                }
                if (Find(m.TopMem) is InstalledProgram q && m.TopMemBytes > res[q].MemPeak) res[q].MemPeak = m.TopMemBytes;
            }
        }
        catch { }

        progress?.Invoke(Tr("Başlangıç programları okunuyor…"));
        try
        {
            foreach (var s in StartupService.Load())
                if (Find((s.ExePath.Length > 0 ? s.ExePath : s.Command).TrimStart('"')) is InstalledProgram p) res[p].Startup.Add(s);
        }
        catch { }

        progress?.Invoke(Tr("Çökme kayıtları okunuyor…"));
        try
        {
            foreach (var pr in ProblemHistory.Scan(30).Where(x => x.Category is ProblemHistory.Category.AppCrash or ProblemHistory.Category.AppHang))
                if (!pr.Subject.StartsWith("PCAsistan", StringComparison.OrdinalIgnoreCase) && Find(pr.Subject) is InstalledProgram p) res[p].Crashes += pr.Count;
        }
        catch { }

        foreach (var a in res.Values) Judge(a);
        return res.Values.OrderByDescending(a => a.Weight).ThenByDescending(a => a.Size).ToList();
    }

    private static void Judge(AppImpact a)
    {
        double unusedDays = a.LastUsed is DateTime t ? (DateTime.Now - t).TotalDays : 9999;
        bool knownUnused = a.LastUsed != null && unusedDays >= 90;
        double gb = a.Size / 1073741824.0;
        // weight: how much the program costs, for sorting
        a.Weight = (int)(Math.Min(40, gb * 4) + Math.Min(40, a.LoadMinutes / 6.0) + (a.StartupOn ? 15 : 0) + Math.Min(30, a.Crashes * 5));

        if (a.Crashes >= 3)
        {
            a.AdviceKind = "update";
            a.Advice = Trf("Son 30 günde {0} kez çöktü ya da dondu: güncelle ya da yeniden kur.", a.Crashes);
            a.Weight += 30;
        }
        else if (a.StartupOn && a.UseMinutes < 1 && unusedDays >= 14)
        {
            a.AdviceKind = "startup";
            a.Advice = a.LastUsed == null ? Tr("Her açılışta başlıyor ama kullanıldığına dair kayıt yok: başlangıçtan çıkar.")
                : Trf("Her açılışta başlıyor ama {0:0} gündür kullanılmadı: başlangıçtan çıkar.", unusedDays);
            a.Weight += 25;
        }
        else if (knownUnused && a.Size >= 500L * 1048576)
        {
            a.AdviceKind = "uninstall";
            a.Advice = Trf("{0:0} gündür kullanılmadı ve {1} yer kaplıyor: gerekmiyorsa kaldır.", unusedDays, Fmt.Bytes(a.Size));
            a.Weight += 20;
        }
        else if (a.LoadMinutes >= 60)
        {
            a.AdviceKind = "load";
            a.Advice = Trf("Bu hafta {0} boyunca işlemciyi en çok yoran program oldu.", a.LoadMinutes >= 120 ? Trf("{0:0.#} saat", a.LoadMinutes / 60.0) : Trf("{0} dakika", a.LoadMinutes));
            a.Weight += 15;
        }
    }
}
