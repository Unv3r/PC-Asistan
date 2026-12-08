using System.IO;
using System.Text.Json;

namespace PCAsistan.Core;

/// <summary>Otomatik güç profili kuralı: koşul sağlanınca güç modu değişir.</summary>
public class ProfileRule
{
    /// <summary>app, battery, ac, time</summary>
    public string Condition { get; set; } = "app";
    /// <summary>Program adı (app) ya da "22:00-07:00" (time)</summary>
    public string Value { get; set; } = "";
    /// <summary>1 Sessiz, 2 Dengeli, 3 Performans</summary>
    public int Mode { get; set; } = 3;
    public bool Enabled { get; set; } = true;
}

/// <summary>Kullanıcı tercihleri (%LocalAppData%\PCAsistan\settings.json).</summary>
public class AppSettings
{
    /// <summary>"auto" (Windows dili), "tr" ya da "en".</summary>
    public string Language { get; set; } = "auto";
    /// <summary>"system" (follow Windows), "dark" or "light".</summary>
    public string Theme { get; set; } = "system";
    public bool TrayOnClose { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool DiskWarnEnabled { get; set; } = true;
    public int DiskWarnPercent { get; set; } = 90;
    public bool AutoCleanEnabled { get; set; }
    public DayOfWeek AutoCleanDay { get; set; } = DayOfWeek.Sunday;
    public int AutoCleanHour { get; set; } = 12;
    public DateTime? LastAutoClean { get; set; }
    public long LastAutoCleanFreed { get; set; }

    public bool AutoRestorePoint { get; set; } = true;
    public bool ScreenTimeEnabled { get; set; } = true;

    public bool GameModeEnabled { get; set; }
    public bool GameModePerformance { get; set; } = true;
    public bool GameModeShowOverlay { get; set; }
    /// <summary>Oyun açılınca kapatılıp oyun bitince yeniden açılacak programların exe yolları.</summary>
    public List<string> GameModeCloseApps { get; set; } = new();

    public bool OverlayVisible { get; set; }
    /// <summary>0 sol üst, 1 sağ üst, 2 sol alt, 3 sağ alt</summary>
    public int OverlayCorner { get; set; } = 0;

    public bool NtfyEnabled { get; set; }
    public string NtfyServer { get; set; } = "https://ntfy.sh";
    public string NtfyTopic { get; set; } = "";
    public bool NtfyDisk { get; set; } = true;
    public bool NtfyTemp { get; set; } = true;
    public bool NtfyClean { get; set; } = true;

    // Yolculuk şarjı: koruma modu geçici olarak kapatıldı; fişten çekilince yeniden açılır
    public DateTime? TravelChargeSince { get; set; }
    public bool TravelChargeSawAc { get; set; }

    // Yedekleme
    public bool BackupEnabled { get; set; }
    public List<string> BackupSources { get; set; } = new();
    public string BackupTarget { get; set; } = "";
    public int BackupKeepDays { get; set; } = 90;
    public DateTime? LastBackup { get; set; }
    public string LastBackupSummary { get; set; } = "";

    // Ani disk dolması alarmı
    public bool SurgeEnabled { get; set; } = true;
    public int SurgeGb { get; set; } = 5;

    // Otomatik güç profilleri
    public bool ProfilesEnabled { get; set; }
    public List<ProfileRule> Profiles { get; set; } = new();

    // Telefondan komut
    public bool RemoteEnabled { get; set; }
    public string RemotePin { get; set; } = "";

    // Mola hatırlatıcı
    public bool BreakEnabled { get; set; }
    public int BreakMinutes { get; set; } = 50;
    public bool EyeRuleEnabled { get; set; }

    // Odak modu
    public List<string> FocusApps { get; set; } = new();
    public List<string> FocusSites { get; set; } = new();
    public int FocusMinutes { get; set; } = 50;
    public DateTime? FocusUntil { get; set; }
    public bool FocusHostsApplied { get; set; }

    // PC Asistan güncellemeleri (GitHub Releases)
    // Ağ: arka planda bağlantı kalitesi kaydı, yeni cihaz bildirimi
    public bool NetHistoryEnabled { get; set; } = true;
    public bool NewDeviceAlert { get; set; }
    public bool PerfHistoryEnabled { get; set; } = true;

    // Kendiliğinden uyarılar ve haftalık sağlık raporu
    public bool AlertsEnabled { get; set; } = true;
    public List<string> AlertsOff { get; set; } = new();
    public Dictionary<string, DateTime> AlertLast { get; set; } = new();
    public bool WeeklyReportEnabled { get; set; } = true;
    public DateTime? LastWeeklyNotice { get; set; }

    public bool UpdateCheckEnabled { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }
    public string SkippedUpdate { get; set; } = "";

    private static readonly string FilePath = Path.Combine(History.Dir, "settings.json");
    private static AppSettings? _current;
    public static AppSettings Current => _current ??= Load();

    private static AppSettings Load()
    {
        try { return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(History.Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
