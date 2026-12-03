using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class ServicesPage : UserControl
{
    private List<ServiceItem> _svcs = new();
    private List<TaskItem> _tasks = new();
    private bool _loaded;

    public ServicesPage()
    {
        InitializeComponent();
        ModeBox.ItemsSource = ServicesService.Modes.Select(m => new KeyValuePair<string, string>(m, ServicesService.ModeName(m))).ToList();
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await Task.WhenAll(LoadServicesAsync(), LoadTasksAsync()); } };
    }

    // ---------- Hizmetler ----------

    private async Task LoadServicesAsync()
    {
        SvcStatus.Text = Tr("Hizmetler yükleniyor…");
        try
        {
            _svcs = await Task.Run(ServicesService.Load);
            var view = CollectionViewSource.GetDefaultView(_svcs);
            view.Filter = SvcFilter;
            SvcGrid.ItemsSource = view;
            UpdateSvcSummary();
        }
        catch (Exception ex) { SvcStatus.Text = Tr("Hizmetler okunamadı: ") + ex.Message; }
    }

    private bool SvcFilter(object o)
    {
        if (o is not ServiceItem s) return false;
        if (SvcThirdParty.IsChecked == true && s.IsMicrosoft) return false;
        if (SvcRunning.IsChecked == true && s.State != "Running") return false;
        var q = SvcSearch.Text.Trim();
        return q == "" || s.DisplayName.Contains(q, StringComparison.CurrentCultureIgnoreCase) || s.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
               || s.Company.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    private void UpdateSvcSummary()
    {
        var shown = _svcs.Where(SvcFilter).ToList();
        SvcStatus.Text = Trf("{0} hizmet gösteriliyor · {1} çalışıyor · ", shown.Count, shown.Count(s => s.State == "Running")) +
                         Trf("{0} Windows ile başlıyor", shown.Count(s => s.Mode is "auto" or "delayed-auto")) +
                         (Sys.IsAdmin ? "" : Tr("   (değişiklik için yönetici izni gerekir)"));
    }

    private void SvcFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        CollectionViewSource.GetDefaultView(_svcs).Refresh();
        UpdateSvcSummary();
    }

    private void SvcGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SvcGrid.SelectedItem is not ServiceItem s) return;
        ModeBox.SelectedValue = s.Mode;
        SvcDetail.Text = (string.IsNullOrWhiteSpace(s.Description) ? Tr("Açıklama yok.") : s.Description) + "\n" + s.Path;
    }

    private bool EnsureAdmin()
    {
        if (Sys.IsAdmin) return true;
        if (Sys.Confirm(Tr("Bu işlem için yönetici izni gerekiyor. PC Asistan yönetici olarak yeniden başlatılsın mı?"), Tr("Yönetici izni")))
            Sys.RestartAsAdmin();
        return false;
    }

    private async void ApplyMode_Click(object sender, RoutedEventArgs e)
    {
        if (SvcGrid.SelectedItem is not ServiceItem s || ModeBox.SelectedValue is not string mode) { Sys.Info(Tr("Önce bir hizmet ve başlangıç türü seç.")); return; }
        if (mode == s.Mode) return;
        if (s.IsMicrosoft && mode == "disabled" &&
            !Sys.Confirm(Trf("“{0}” bir Windows hizmeti. Devre dışı bırakmak bazı özellikleri bozabilir.\n\nYine de devre dışı bırakılsın mı?", s.DisplayName), Tr("Dikkat")))
            return;
        if (!EnsureAdmin()) return;
        var prev = s.Mode;
        var err = await Task.Run(() => ServicesService.SetStartMode(s.Name, mode, prev, log: true));
        if (err != null) { Sys.Info(Tr("Değiştirilemedi: ") + err); return; }
        s.Mode = mode;
        SvcStatus.Text = Trf("✓ “{0}” başlangıç türü: {1}. Geçmiş sayfasından geri alabilirsin.", s.DisplayName, ServicesService.ModeName(mode));
    }

    private async void StartSvc_Click(object sender, RoutedEventArgs e)
    {
        if (SvcGrid.SelectedItem is not ServiceItem s) return;
        if (!EnsureAdmin()) return;
        SvcStatus.Text = Trf("“{0}” başlatılıyor…", s.DisplayName);
        var err = await Task.Run(() => ServicesService.Start(s.Name));
        await Task.Delay(800);
        s.State = await Task.Run(() => ServicesService.CurrentState(s.Name));
        SvcStatus.Text = err == null ? Trf("✓ “{0}” başlatıldı.", s.DisplayName) : Tr("Başlatılamadı: ") + err;
    }

    private async void StopSvc_Click(object sender, RoutedEventArgs e)
    {
        if (SvcGrid.SelectedItem is not ServiceItem s) return;
        if (!Sys.Confirm(Trf("“{0}” hizmeti durdurulsun mu?\n\nBaşlangıç türü değişmez; bilgisayar yeniden başlayınca yine çalışabilir.", s.DisplayName), Tr("Hizmeti durdur"))) return;
        if (!EnsureAdmin()) return;
        SvcStatus.Text = Trf("“{0}” durduruluyor…", s.DisplayName);
        var err = await Task.Run(() => ServicesService.Stop(s.Name, s.DisplayName));
        await Task.Delay(800);
        s.State = await Task.Run(() => ServicesService.CurrentState(s.Name));
        SvcStatus.Text = err == null ? Trf("✓ “{0}” durduruldu.", s.DisplayName) : Tr("Durdurulamadı: ") + err;
    }

    // ---------- Zamanlanmış görevler ----------

    private async Task LoadTasksAsync()
    {
        TaskStatus.Text = Tr("Görevler yükleniyor…");
        try
        {
            _tasks = await Task.Run(TasksService.Load);
            var view = CollectionViewSource.GetDefaultView(_tasks);
            view.Filter = TaskFilter;
            TaskGrid.ItemsSource = view;
            UpdateTaskSummary();
        }
        catch (Exception ex) { TaskStatus.Text = Tr("Görevler okunamadı: ") + ex.Message; }
    }

    private bool TaskFilter(object o)
    {
        if (o is not TaskItem t) return false;
        if (TaskHideMs.IsChecked == true && t.IsMicrosoft) return false;
        var q = TaskSearch.Text.Trim();
        return q == "" || t.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || t.Action.Contains(q, StringComparison.OrdinalIgnoreCase)
               || t.Folder.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateTaskSummary()
    {
        var shown = _tasks.Where(TaskFilter).ToList();
        TaskStatus.Text = Trf("{0} görev gösteriliyor · {1} etkin", shown.Count, shown.Count(t => t.Enabled));
    }

    private void TaskFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;
        CollectionViewSource.GetDefaultView(_tasks).Refresh();
        UpdateTaskSummary();
    }

    private void TaskGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TaskGrid.SelectedItem is not TaskItem t) return;
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(t.Description)) parts.Add(t.Description.Trim());
        if (!string.IsNullOrWhiteSpace(t.Author)) parts.Add(Tr("Oluşturan: ") + t.Author);
        parts.Add(Tr("Yol: ") + t.Path);
        if (t.LastRun != null) parts.Add(Trf("Son sonuç kodu: 0x{0:X}", t.LastResult));
        TaskDetail.Text = string.Join("\n", parts);
    }

    private async Task ToggleTask(bool enable)
    {
        if (TaskGrid.SelectedItem is not TaskItem t) { Sys.Info(Tr("Önce bir görev seç.")); return; }
        if (t.Enabled == enable) return;
        if (!enable && t.IsMicrosoft &&
            !Sys.Confirm(Trf("“{0}” bir Windows görevi. Devre dışı bırakmak bakım işlerini etkileyebilir.\n\nDevam edilsin mi?", t.Name), Tr("Dikkat")))
            return;
        var err = await Task.Run(() => TasksService.SetEnabled(t.Path, enable, log: true));
        if (err != null)
        {
            if (!Sys.IsAdmin && Sys.Confirm(err + Tr("\n\nYönetici olarak yeniden başlatılsın mı?"), Tr("Yönetici izni"))) Sys.RestartAsAdmin();
            else if (Sys.IsAdmin) Sys.Info(Tr("Değiştirilemedi: ") + err);
            return;
        }
        t.Enabled = enable;
        TaskStatus.Text = Trf("✓ “{0}” {1}. Geçmiş sayfasından geri alabilirsin.", t.Name, (enable ? Tr("etkinleştirildi") : Tr("devre dışı bırakıldı")));
    }

    private async void EnableTask_Click(object sender, RoutedEventArgs e) => await ToggleTask(true);
    private async void DisableTask_Click(object sender, RoutedEventArgs e) => await ToggleTask(false);

    private async void RunTask_Click(object sender, RoutedEventArgs e)
    {
        if (TaskGrid.SelectedItem is not TaskItem t) return;
        if (!Sys.Confirm(Trf("“{0}” görevi şimdi çalıştırılsın mı?\n\n{1}", t.Name, t.Action), Tr("Görevi çalıştır"))) return;
        var err = await Task.Run(() => TasksService.Run(t.Path));
        TaskStatus.Text = err == null ? Trf("✓ “{0}” başlatıldı.", t.Name) : Tr("Çalıştırılamadı: ") + err;
    }
}
