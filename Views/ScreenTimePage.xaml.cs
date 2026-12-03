using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PCAsistan.Core;

namespace PCAsistan.Views;

public record AppTime(string Name, string Path, int Seconds, double Percent)
{
    public string TimeText => Dur(Seconds);
    public static string Dur(int s) => s >= 3600 ? Trf("{0} sa {1} dk", s / 3600, s % 3600 / 60) : s >= 60 ? Trf("{0} dk", s / 60) : Trf("{0} sn", s);
}

public partial class ScreenTimePage : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };

    public ScreenTimePage()
    {
        InitializeComponent();
        Enabled.IsChecked = AppSettings.Current.ScreenTimeEnabled;
        DaysChart.BarColor = Color.FromRgb(0x4F, 0x8C, 0xFF);
        HoursChart.BarColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
        DaysChart.Format = v => AppTime.Dur((int)v);
        HoursChart.Format = v => AppTime.Dur((int)v);
        _timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) => { if (IsVisible) { Refresh(); _timer.Start(); _focusTimer.Start(); ShowFocus(); } else { _timer.Stop(); _focusTimer.Stop(); } };
        InitFocus();
    }

    // ---------------- Odak modu ve mola ----------------
    private readonly DispatcherTimer _focusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _focusReady;

    private void InitFocus()
    {
        var s = AppSettings.Current;
        foreach (ComboBoxItem i in FocusLen.Items) if ((string)i.Tag == s.FocusMinutes.ToString()) i.IsSelected = true;
        if (FocusLen.SelectedIndex < 0) FocusLen.SelectedIndex = 1;
        FocusApps.ItemsSource = s.FocusApps.ToList();
        FocusSites.Text = string.Join(", ", s.FocusSites);
        BreakOn.IsChecked = s.BreakEnabled;
        EyeOn.IsChecked = s.EyeRuleEnabled;
        foreach (ComboBoxItem i in BreakLen.Items) if ((string)i.Tag == s.BreakMinutes.ToString()) i.IsSelected = true;
        if (BreakLen.SelectedIndex < 0) BreakLen.SelectedIndex = 2;
        _focusTimer.Tick += (_, _) => ShowFocus();
        FocusService.Changed += () => Dispatcher.BeginInvoke(ShowFocus);
        _focusReady = true;
        ShowFocus();
    }

    private void ShowFocus()
    {
        bool on = FocusService.Active;
        FocusBtn.Content = on ? Tr("Bitir") : Tr("Odaklan");
        FocusSetup.IsEnabled = !on;
        if (on)
        {
            var r = FocusService.Remaining;
            FocusState.Text = Trf("Odaklanıyorsun · {0:00}:{1:00} kaldı", (int)r.TotalMinutes, r.Seconds);
        }
        else FocusState.Text = FocusService.StaleHostsBlock
            ? Tr("Önceki odak modundan kalan site engeli var; kaldırmak için PC Asistan'ı yönetici olarak başlat.")
            : Tr("Seçtiğin programları ve siteleri belirli bir süre engeller.");
        FocusNote.Text = Sys.IsAdmin ? Tr("Siteler bu bilgisayardaki tüm tarayıcılarda engellenir; süre bitince kendiliğinden açılır.")
                                     : Tr("Site engelleme için PC Asistan yönetici olarak çalışmalı; programlar her durumda engellenir.");
    }

    private void FocusPick_Open(object? sender, EventArgs e) => FocusPick.ItemsSource = AutomationPage.RunningAppList();

    private void FocusAdd_Click(object sender, RoutedEventArgs e)
    {
        if (FocusPick.SelectedValue is not string path) { Sys.Info(Tr("Açılır listeden çalışan bir program seç.")); return; }
        var name = System.IO.Path.GetFileName(path);
        var s = AppSettings.Current;
        if (!s.FocusApps.Contains(name, StringComparer.OrdinalIgnoreCase)) s.FocusApps.Add(name);
        s.Save();
        FocusApps.ItemsSource = s.FocusApps.ToList();
    }

    private void FocusRemove_Click(object sender, RoutedEventArgs e)
    {
        if (FocusApps.SelectedItem is not string n) return;
        AppSettings.Current.FocusApps.RemoveAll(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
        AppSettings.Current.Save();
        FocusApps.ItemsSource = AppSettings.Current.FocusApps.ToList();
    }

    private void FocusSites_Changed(object sender, RoutedEventArgs e)
    {
        var s = AppSettings.Current;
        s.FocusSites = FocusSites.Text.Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        s.Save();
    }

    private void Focus_Click(object sender, RoutedEventArgs e)
    {
        if (FocusService.Active)
        {
            if (Sys.Confirm(Tr("Odak modunu şimdi bitirmek istediğine emin misin?"), Tr("Odak modu"))) FocusService.StopFocus();
            ShowFocus();
            return;
        }
        FocusSites_Changed(sender, e);
        int min = int.Parse((string)((ComboBoxItem)FocusLen.SelectedItem).Tag);
        var s = AppSettings.Current;
        if (s.FocusApps.Count > 0 && !Sys.Confirm(Trf("Odak modu {0} dakika sürecek. Şu programlar açıksa hemen kapatılacak (kaydedilmemiş işin varsa önce kaydet):\n\n{1}\n\nBaşlatılsın mı?", min, string.Join(", ", s.FocusApps)), Tr("Odak modu"))) return;
        var warn = FocusService.StartFocus(min);
        if (warn != null) Sys.Info(warn);
        ShowFocus();
    }

    private void Break_Changed(object sender, RoutedEventArgs e)
    {
        if (!_focusReady) return;
        var s = AppSettings.Current;
        s.BreakEnabled = BreakOn.IsChecked == true;
        s.EyeRuleEnabled = EyeOn.IsChecked == true;
        if (BreakLen.SelectedItem is ComboBoxItem { Tag: string t }) s.BreakMinutes = int.Parse(t);
        s.Save();
    }

    private void Refresh()
    {
        var today = DateTime.Today;
        var days = ScreenTimeService.LoadRange(today.AddDays(-29), today);
        var t = days[^1];
        Today.Text = AppTime.Dur(t.Total);
        TodayNote.Text = t.Apps.Count == 0 ? Tr("Henüz kayıt yok") : Trf("{0} farklı program", t.Apps.Count);

        var week = days.TakeLast(7).ToList();
        var activeDays = week.Where(d => d.Total > 0).ToList();
        WeekAvg.Text = activeDays.Count == 0 ? "–" : AppTime.Dur((int)activeDays.Average(d => d.Total));
        WeekNote.Text = activeDays.Count == 0 ? "" : Trf("{0} günlük kayıt", activeDays.Count);
        var weekApps = Merge(week);
        if (weekApps.Count > 0)
        {
            TopApp.Text = weekApps[0].Name;
            TopNote.Text = Trf("{0} · günde ortalama {1}", weekApps[0].TimeText, AppTime.Dur(weekApps[0].Seconds / Math.Max(1, activeDays.Count)));
        }

        var tr = Loc.Culture;
        var last14 = days.TakeLast(14).ToList();
        DaysChart.Items = last14.Select(d => (d.Date == today ? Tr("Bugün") : d.Date.ToString("ddd", tr), (double)d.Total)).ToList();
        DaysChart.HighlightIndex = DaysChart.Items.Count - 1;
        DaysChart.Refresh();
        HoursChart.Items = Enumerable.Range(0, 24).Select(h => ($"{h:00}", (double)t.Hours[h])).ToList();
        HoursChart.HighlightIndex = DateTime.Now.Hour;
        HoursChart.Refresh();

        ShowApps(days);

        if (!ScreenTimeService.Running && AppSettings.Current.ScreenTimeEnabled) ScreenTimeService.Start();
    }

    private void ShowApps(List<DayUsage> days)
    {
        int range = RangeBox.SelectedIndex switch { 1 => 7, 2 => 30, _ => 1 };
        var apps = Merge(days.TakeLast(range));
        Apps.ItemsSource = apps.Take(25).ToList();
        NoData.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static List<AppTime> Merge(IEnumerable<DayUsage> days)
    {
        var sum = new Dictionary<string, int>();
        var paths = new Dictionary<string, string>();
        foreach (var d in days)
        {
            foreach (var (k, v) in d.Apps) sum[k] = sum.GetValueOrDefault(k) + v;
            foreach (var (k, v) in d.Paths) paths[k] = v;
        }
        int max = sum.Count == 0 ? 1 : sum.Values.Max();
        return sum.OrderByDescending(kv => kv.Value)
                  .Select(kv => new AppTime(kv.Key, paths.GetValueOrDefault(kv.Key) ?? "", kv.Value, kv.Value * 100.0 / max)).ToList();
    }

    private void Range_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ShowApps(ScreenTimeService.LoadRange(DateTime.Today.AddDays(-29), DateTime.Today));
    }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.ScreenTimeEnabled = Enabled.IsChecked == true;
        AppSettings.Current.Save();
        if (AppSettings.Current.ScreenTimeEnabled) ScreenTimeService.Start(); else ScreenTimeService.Stop();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!Sys.Confirm(Tr("Tüm ekran süresi kayıtları silinsin mi?"), Tr("Verileri sil"))) return;
        ScreenTimeService.DeleteAll();
        Refresh();
    }
}
