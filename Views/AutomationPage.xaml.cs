using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class AutomationPage : UserControl
{
    private bool _ready;
    private static readonly DayOfWeek[] Days =
        { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };

    public AutomationPage()
    {
        InitializeComponent();
        var tr = Loc.Culture;
        DayBox.ItemsSource = Days.Select(d => tr.DateTimeFormat.GetDayName(d)).ToList();
        HourBox.ItemsSource = Enumerable.Range(0, 24).Select(h => $"{h:00}:00").ToList();
        LangBox.ItemsSource = new[] { Tr("Otomatik (Windows dili)") }.Concat(Loc.Languages.Select(l => l.Name)).ToList();
        var cur = AppSettings.Current.Language;
        LangBox.SelectedIndex = Math.Max(0, Array.FindIndex(Loc.Languages, l => l.Code == cur) + 1);
        BuildThemeChoices();
        Loaded += async (_, _) => await LoadAsync();
    }

    // ---- Theme: three cards with a small picture of the window ----

    private void BuildThemeChoices()
    {
        var mode = Theme.Mode;
        foreach (var (key, label) in new[] { ("system", Tr("Windows'a uy")), ("dark", Tr("Koyu tema")), ("light", Tr("Açık tema")) })
        {
            var preview = key == "system"
                ? new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() }, Children = { Mini(true, 0), Mini(false, 1) } }
                : (UIElement)Mini(key == "dark", -1);
            var sp = new StackPanel();
            sp.Children.Add(new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = preview, Width = 150, Height = 86 });
            sp.Children.Add(new TextBlock { Text = label, Margin = new Thickness(2, 8, 0, 0), FontWeight = FontWeights.SemiBold, Foreground = Ui.Br("TextPrimary") });
            var rb = new RadioButton { Content = sp, GroupName = "theme", Style = Ui.St("ThemeChoice"), IsChecked = mode == key, Tag = key };
            System.Windows.Automation.AutomationProperties.SetName(rb, label);
            rb.Checked += (_, _) =>
            {
                // The page is rebuilt by the theme change, so switch after this click has finished
                if (rb.Tag is string k && k != Theme.Mode) Dispatcher.BeginInvoke(() => Theme.Set(k));
            };
            ThemePanel.Children.Add(rb);
        }
    }

    /// <summary>A small drawing of the window in dark or light colours (half of it when <paramref name="col"/> ≥ 0).</summary>
    private static FrameworkElement Mini(bool dark, int col)
    {
        System.Windows.Media.Brush B(string hex) => new System.Windows.Media.SolidColorBrush(Theme.C(hex));
        string bg = dark ? "#111318" : "#E4E6EA", side = dark ? "#16181F" : "#DCDFE4", card = dark ? "#1B1E26" : "#EFF0F3",
               line = dark ? "#2E323D" : "#CED2D9", text = dark ? "#5C6270" : "#C3C7D0", acc = dark ? "#4F8CFF" : "#2B6BE6";
        var g = new Grid { Background = B(bg), ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(36) }, new ColumnDefinition() } };
        var sideP = new StackPanel { Background = B(side), Margin = new Thickness(0) };
        sideP.Children.Add(new Border { Height = 5, Width = 22, CornerRadius = new CornerRadius(2), Background = B(acc), Margin = new Thickness(0, 12, 0, 6) });
        for (int i = 0; i < 4; i++) sideP.Children.Add(new Border { Height = 4, Width = 22, CornerRadius = new CornerRadius(2), Background = B(text), Margin = new Thickness(0, 0, 0, 6) });
        g.Children.Add(sideP);
        var content = new StackPanel { Margin = new Thickness(8, 10, 8, 0) };
        content.Children.Add(new Border { Height = 6, Width = 50, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3), Background = B(text), Margin = new Thickness(0, 0, 0, 8) });
        for (int i = 0; i < 2; i++)
            content.Children.Add(new Border
            {
                Height = 22, CornerRadius = new CornerRadius(4), Background = B(card), BorderBrush = B(line), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 6),
                Child = new Border { Height = 4, Width = i == 0 ? 40 : 28, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0, 0, 0), CornerRadius = new CornerRadius(2), Background = B(i == 0 ? acc : text) }
            });
        Grid.SetColumn(content, 1);
        g.Children.Add(content);
        if (col < 0) return g;
        // Half of a full-width drawing: the left half dark, the right half light
        var holder = new Canvas { ClipToBounds = true };
        g.Width = 150; g.Height = 86;
        Canvas.SetLeft(g, col == 0 ? 0 : -75);
        holder.Children.Add(g);
        Grid.SetColumn(holder, col);
        return holder;
    }

    private async Task LoadAsync()
    {
        _ready = false;
        var s = AppSettings.Current;
        TrayOnClose.IsChecked = s.TrayOnClose;
        UpdAuto.IsChecked = s.UpdateCheckEnabled;
        ShowUpdStatus();
        StartWithWindows.IsChecked = Autostart.IsEnabled();
        DiskWarn.IsChecked = s.DiskWarnEnabled;
        Alerts.IsChecked = s.AlertsEnabled;
        WeeklyReport.IsChecked = s.WeeklyReportEnabled;
        AlertKinds.Children.Clear();
        foreach (var (key, title, text) in AlertService.Kinds)
        {
            var cb = new CheckBox { Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Inlines =
                {
                    new System.Windows.Documents.Run(Tr(title)) { Foreground = (System.Windows.Media.Brush)FindResource("TextPrimary") },
                    new System.Windows.Documents.Run(" · " + Tr(text)) { Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary") }
                } }, IsChecked = !s.AlertsOff.Contains(key), Margin = new Thickness(0, 0, 0, 6), IsEnabled = s.AlertsEnabled, Tag = key };
            cb.Click += (_, _) => { AlertService.SetOn(key, cb.IsChecked == true); Saved(); };
            AlertKinds.Children.Add(cb);
        }
        WarnSlider.Value = s.DiskWarnPercent;
        WarnValue.Text = Trf("%{0}", s.DiskWarnPercent);
        DayBox.SelectedIndex = Array.IndexOf(Days, s.AutoCleanDay);
        HourBox.SelectedIndex = s.AutoCleanHour;
        bool exists = await Task.Run(Autostart.AutoCleanTaskExists);
        AutoClean.IsChecked = exists;
        if (s.AutoCleanEnabled != exists) { s.AutoCleanEnabled = exists; s.Save(); }
        ShowLast();

        GameMode.IsChecked = s.GameModeEnabled;
        GamePerf.IsChecked = s.GameModePerformance;
        GameOverlay.IsChecked = s.GameModeShowOverlay;
        CloseApps.ItemsSource = s.GameModeCloseApps.ToList();
        Overlay.IsChecked = OverlayWindow.IsShown;
        CornerBox.SelectedIndex = s.OverlayCorner;
        Ntfy.IsChecked = s.NtfyEnabled;
        NtfyServer.Text = s.NtfyServer;
        NtfyTopic.Text = s.NtfyTopic;
        NtfyDisk.IsChecked = s.NtfyDisk;
        NtfyTemp.IsChecked = s.NtfyTemp;
        NtfyClean.IsChecked = s.NtfyClean;
        Surge.IsChecked = s.SurgeEnabled;
        foreach (ComboBoxItem i in SurgeGb.Items) i.IsSelected = (string)i.Tag == s.SurgeGb.ToString();
        Profiles.IsChecked = s.ProfilesEnabled;
        Rules.ItemsSource = s.Profiles;
        ShowProfileNote();
        Remote.IsChecked = s.RemoteEnabled;
        RemotePin.Text = s.RemotePin;
        ShowRemoteHelp();
        _ready = true;
    }

    // ---- Oyun modu ----
    private void Game_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var s = AppSettings.Current;
        s.GameModeEnabled = GameMode.IsChecked == true;
        s.GameModePerformance = GamePerf.IsChecked == true;
        s.GameModeShowOverlay = GameOverlay.IsChecked == true;
        s.Save();
        Saved(s.GameModeEnabled ? Tr("✓ Oyun modu açık. Kütüphanedeki bir oyun ön plana gelince birkaç saniye içinde devreye girer.") : Tr("✓ Ayarlar kaydedildi."));
    }

    private void RunningApps_Open(object? sender, EventArgs e) => RunningApps.ItemsSource = RunningAppList();

    /// <summary>Kullanıcının çalışan programları: exe yolu → "Açıklama (dosya.exe)".</summary>
    public static List<KeyValuePair<string, string>> RunningAppList()
    {
        var self = Environment.ProcessPath ?? "";
        var apps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            try
            {
                if (p.SessionId == 0) continue;
                var path = p.MainModule?.FileName;
                if (path == null || path.Equals(self, StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)) continue;
                if (apps.ContainsKey(path)) continue;
                string desc = p.ProcessName;
                try { var d = p.MainModule!.FileVersionInfo.FileDescription; if (!string.IsNullOrWhiteSpace(d)) desc = d.Trim(); } catch { }
                apps[path] = $"{desc}  ({System.IO.Path.GetFileName(path)})";
            }
            catch { }
            finally { p.Dispose(); }
        }
        return apps.OrderBy(a => a.Value).ToList();
    }

    private void AddCloseApp_Click(object sender, RoutedEventArgs e)
    {
        if (RunningApps.SelectedValue is not string path) { Sys.Info(Tr("Açılır listeden çalışan bir program seç.")); return; }
        var s = AppSettings.Current;
        if (!s.GameModeCloseApps.Contains(path, StringComparer.OrdinalIgnoreCase)) s.GameModeCloseApps.Add(path);
        s.Save();
        CloseApps.ItemsSource = s.GameModeCloseApps.ToList();
        Saved();
    }

    private void RemoveCloseApp_Click(object sender, RoutedEventArgs e)
    {
        if (CloseApps.SelectedItem is not string path) return;
        AppSettings.Current.GameModeCloseApps.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        AppSettings.Current.Save();
        CloseApps.ItemsSource = AppSettings.Current.GameModeCloseApps.ToList();
        Saved();
    }

    // ---- İzleme penceresi ----
    private void Overlay_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if ((Overlay.IsChecked == true) != OverlayWindow.IsShown) OverlayWindow.Toggle();
    }

    private void Corner_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        AppSettings.Current.OverlayCorner = CornerBox.SelectedIndex;
        AppSettings.Current.Save();
        OverlayWindow.Reposition();
        Saved();
    }

    // ---- Telefon bildirimleri ----
    private void SaveNtfy()
    {
        var s = AppSettings.Current;
        s.NtfyEnabled = Ntfy.IsChecked == true;
        s.NtfyServer = string.IsNullOrWhiteSpace(NtfyServer.Text) ? "https://ntfy.sh" : NtfyServer.Text.Trim();
        s.NtfyTopic = NtfyTopic.Text.Trim();
        s.NtfyDisk = NtfyDisk.IsChecked == true;
        s.NtfyTemp = NtfyTemp.IsChecked == true;
        s.NtfyClean = NtfyClean.IsChecked == true;
        s.Save();
    }

    private void Ntfy_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        if (Ntfy.IsChecked == true && string.IsNullOrWhiteSpace(NtfyTopic.Text)) NtfyTopic.Text = NotifyService.NewTopic();
        SaveNtfy();
        Saved();
    }

    private void NtfyText_Changed(object sender, RoutedEventArgs e) { if (_ready) { SaveNtfy(); Saved(); } }

    private void NtfyRandom_Click(object sender, RoutedEventArgs e)
    {
        NtfyTopic.Text = NotifyService.NewTopic();
        SaveNtfy();
        Saved();
    }

    private void NtfyCopy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(NtfyTopic.Text); NtfyStatus.Text = Tr("Konu adı kopyalandı."); } catch { }
    }

    private async void NtfyTest_Click(object sender, RoutedEventArgs e)
    {
        SaveNtfy();
        if (string.IsNullOrWhiteSpace(AppSettings.Current.NtfyTopic)) { NtfyStatus.Text = Tr("Önce bir konu adı gir ya da “Rastgele ad”a bas."); return; }
        NtfyStatus.Text = Tr("Gönderiliyor…");
        var err = await NotifyService.SendAsync("PC Asistan", Tr("Deneme bildirimi: telefon bildirimleri çalışıyor."), 3, "white_check_mark", force: true);
        NtfyStatus.Text = err == null ? Tr("✓ Gönderildi. Telefonunda göründüyse kurulum tamam.") : Tr("Gönderilemedi: ") + err;
    }

    private void ShowLast()
    {
        var s = AppSettings.Current;
        LastClean.Text = s.LastAutoClean is DateTime t
            ? Trf("Son otomatik temizlik: {0:dd.MM.yyyy HH:mm} · {1} boşaltıldı", t, Fmt.Bytes(s.LastAutoCleanFreed))
            : Tr("Henüz otomatik temizlik yapılmadı.");
    }

    private void Saved(string? msg = null) => SavedNote.Text = msg ?? Tr("✓ Ayarlar kaydedildi.");

    private void Lang_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LangBox.SelectedIndex < 0) return;
        var code = LangBox.SelectedIndex == 0 ? "auto" : Loc.Languages[LangBox.SelectedIndex - 1].Code;
        var s = AppSettings.Current;
        if (s.Language == code) return;
        s.Language = code; s.Save();
        bool differs = Loc.Resolve(code) != Loc.Lang;
        LangRestart.Visibility = differs ? Visibility.Visible : Visibility.Collapsed;
        LangNote.Text = differs ? Tr("Yeni dil için PC Asistan'ı yeniden başlat.") : Tr("Dil değişikliği PC Asistan yeniden başlatılınca uygulanır.");
    }

    private void ShowUpdStatus(string? extra = null)
    {
        var s = AppSettings.Current;
        var text = Trf("Bu sürüm: {0}", Installer.Version);
        if (s.LastUpdateCheck is DateTime t) text += "  ·  " + Trf("son denetim: {0}", t.ToString("g", Loc.Culture));
        UpdStatus.Text = extra == null ? text : text + "\n" + extra;
    }

    private void UpdAuto_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.UpdateCheckEnabled = UpdAuto.IsChecked == true;
        AppSettings.Current.Save();
        Saved();
    }

    private async void UpdCheck_Click(object sender, RoutedEventArgs e)
    {
        UpdCheckBtn.IsEnabled = false;
        ShowUpdStatus(Tr("Denetleniyor…"));
        try
        {
            var u = await AppUpdate.CheckAsync();
            if (u == null) ShowUpdStatus(Tr("✓ En son sürümü kullanıyorsun."));
            else
            {
                ShowUpdStatus(Trf("PC Asistan {0} hazır. Pencerenin üstündeki şeritten güncelleyebilirsin.", u.Version));
                if (Window.GetWindow(this) is MainWindow mw) mw.ShowUpdate(u, fromUser: true);
            }
        }
        catch (Exception ex)
        {
            ShowUpdStatus(Tr("Denetlenemedi: ") + ex.Message);
        }
        finally { UpdCheckBtn.IsEnabled = true; }
    }

    private void LangRestart_Click(object sender, RoutedEventArgs e) => App.Current.Restart();

    private void Alerts_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var s = AppSettings.Current;
        s.AlertsEnabled = Alerts.IsChecked == true;
        s.WeeklyReportEnabled = WeeklyReport.IsChecked == true;
        s.Save();
        foreach (UIElement c in AlertKinds.Children) c.IsEnabled = s.AlertsEnabled;
        Saved();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var s = AppSettings.Current;
        s.TrayOnClose = TrayOnClose.IsChecked == true;
        s.DiskWarnEnabled = DiskWarn.IsChecked == true;
        s.DiskWarnPercent = (int)WarnSlider.Value;
        s.Save();
        Saved();
    }

    private void Slider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (WarnValue == null) return;
        WarnValue.Text = Trf("%{0}", (int)WarnSlider.Value);
        Save_Click(sender, e);
    }

    private void Autostart_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Autostart.Set(StartWithWindows.IsChecked == true);
            Saved(StartWithWindows.IsChecked == true ? Tr("✓ Windows açılışında arka planda başlayacak.") : Tr("✓ Windows açılışında başlatma kapatıldı."));
        }
        catch (Exception ex) { Sys.Info(Tr("Ayar değiştirilemedi: ") + ex.Message); }
    }

    private async void AutoClean_Click(object sender, RoutedEventArgs e) => await ApplySchedule();

    private async void Schedule_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        var s = AppSettings.Current;
        s.AutoCleanDay = Days[Math.Max(0, DayBox.SelectedIndex)];
        s.AutoCleanHour = Math.Max(0, HourBox.SelectedIndex);
        s.Save();
        if (AutoClean.IsChecked == true) await ApplySchedule();
    }

    private async Task ApplySchedule()
    {
        if (!_ready) return;
        var s = AppSettings.Current;
        bool on = AutoClean.IsChecked == true;
        var day = s.AutoCleanDay; var hour = s.AutoCleanHour;
        var err = await Task.Run(() => Autostart.SetAutoClean(on, day, hour));
        if (err != null)
        {
            Sys.Info(Tr("Zamanlanmış görev oluşturulamadı:\n") + err);
            AutoClean.IsChecked = false;
            on = false;
        }
        s.AutoCleanEnabled = on; s.Save();
        ActionLog.Add(ActionKind.Other, on ? Trf("Haftalık temizlik açıldı ({0} {1})", DayBox.SelectedItem, HourBox.SelectedItem) : Tr("Haftalık temizlik kapatıldı"));
        Saved(on ? Trf("✓ Her {0} saat {1}'da otomatik temizlik yapılacak.", DayBox.SelectedItem, HourBox.SelectedItem) : Tr("✓ Otomatik temizlik kapatıldı."));
    }

    private async void RunNow_Click(object sender, RoutedEventArgs e)
    {
        RunNowBtn.IsEnabled = false;
        LastClean.Text = Tr("Temizleniyor…");
        long freed = await Task.Run(Autostart.RunSafeClean);
        ShowLast();
        RunNowBtn.IsEnabled = true;
        App.Current.Tray?.Notify(Tr("Temizlik tamamlandı"), Trf("{0} alan boşaltıldı.", Fmt.Bytes(freed)));
    }

    private void TestNotify_Click(object sender, RoutedEventArgs e)
    {
        var c = SystemInfo.Volumes().FirstOrDefault();
        App.Current.Tray?.Notify(c != null ? Trf("{0} %{1:0} dolu", c.Title, c.Percent) : Tr("Disk uyarısı"),
                                 c != null ? Trf("{0} boş alan var. (Bu bir örnek bildirimdir.)", Fmt.Bytes(c.Free)) : Tr("Örnek bildirim."),
                                 System.Windows.Forms.ToolTipIcon.Warning);
    }

    // ---- Ani dolma alarmı ----
    private void Surge_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var s = AppSettings.Current;
        s.SurgeEnabled = Surge.IsChecked == true;
        if (SurgeGb.SelectedItem is ComboBoxItem { Tag: string t }) s.SurgeGb = int.Parse(t);
        s.Save();
        if (s.SurgeEnabled) DiskWatchService.Start(); else if (!InstallTrackerService.Tracking) DiskWatchService.Stop();
        Saved();
    }

    // ---- Otomatik profiller ----
    private void ShowProfileNote()
    {
        var s = AppSettings.Current;
        ProfileNote.Text = !s.ProfilesEnabled ? "" : ProfileService.ActiveRule is string r ? Trf("Şu an geçerli: {0}", r) : s.Profiles.Count == 0 ? Tr("Henüz kural yok.") : Tr("Şu an uyan kural yok; senin seçtiğin mod kullanılıyor.");
    }

    private void Profiles_Click(object sender, RoutedEventArgs e)
    {
        var s = AppSettings.Current;
        s.ProfilesEnabled = Profiles.IsChecked == true;
        s.Save();
        ShowProfileNote();
        Saved(s.ProfilesEnabled ? Tr("✓ Otomatik profiller açık; kurallar 15 saniyede bir denetlenir.") : Tr("✓ Otomatik profiller kapalı."));
    }

    private void Rule_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        AppSettings.Current.Save();
        Saved();
    }

    private void RuleAdd_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.Current.Profiles.Add(new ProfileRule { Condition = "app", Value = "", Mode = 3 });
        AppSettings.Current.Save();
        Rules.ItemsSource = null; Rules.ItemsSource = AppSettings.Current.Profiles;
    }

    private void RuleDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ProfileRule r }) return;
        AppSettings.Current.Profiles.Remove(r);
        AppSettings.Current.Save();
        Rules.ItemsSource = null; Rules.ItemsSource = AppSettings.Current.Profiles;
    }

    private void RuleSamples_Click(object sender, RoutedEventArgs e)
    {
        var s = AppSettings.Current;
        void Add(string c, string v, int m) { if (!s.Profiles.Any(r => r.Condition == c && r.Value == v)) s.Profiles.Add(new ProfileRule { Condition = c, Value = v, Mode = m }); }
        Add("app", "studio64.exe", 3);   // Android Studio
        Add("app", "Docker Desktop.exe", 3);
        Add("time", "23:00-07:00", 1);
        Add("battery", "", 1);
        s.Save();
        Rules.ItemsSource = null; Rules.ItemsSource = s.Profiles;
        Saved(Tr("✓ Örnek kurallar eklendi: Android Studio ve Docker açıkken Performans, gece ve pilde Sessiz. İstediğin gibi düzenleyebilirsin."));
    }

    // ---- Telefondan komut ----
    private void ShowRemoteHelp()
    {
        var s = AppSettings.Current;
        RemoteHelp.Text = string.IsNullOrWhiteSpace(s.NtfyTopic)
            ? Tr("Önce yukarıda bir konu adı belirle.")
            : Trf("ntfy uygulamasında “{0}” konusuna da abone ol ve komutları oraya yaz, ör. “{1} durum”. ", RemoteService.CommandTopic, (s.RemotePin.Length >= 4 ? s.RemotePin : "1234")) +
              Tr("Yanıtlar normal bildirim konusuna gelir. 5 dakikadan eski komutlar çalıştırılmaz.\n\n") + RemoteService.Help;
    }

    private void Remote_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var s = AppSettings.Current;
        var pin = RemotePin.Text.Trim();
        if (Remote.IsChecked == true && (pin.Length < 4 || !pin.All(char.IsDigit)))
        {
            if (sender == Remote) { Sys.Info(Tr("Önce en az 4 haneli bir PIN belirle (yalnızca rakam).")); Remote.IsChecked = false; }
            s.RemoteEnabled = false;
        }
        else s.RemoteEnabled = Remote.IsChecked == true;
        if (s.RemoteEnabled && !s.NtfyEnabled) { Sys.Info(Tr("Komutların çalışması için “Önemli uyarıları telefonuma da gönder” de açık olmalı.")); }
        s.RemotePin = pin;
        s.Save();
        if (s.RemoteEnabled) RemoteService.Start();
        ShowRemoteHelp();
        Saved(s.RemoteEnabled ? Tr("✓ Telefondan komut açık.") : Tr("✓ Ayarlar kaydedildi."));
    }
}
