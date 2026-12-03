using System.IO;
using System.Windows;
using System.Windows.Controls;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class RelocatePage : UserControl
{
    private List<RelocCandidate> _items = new();
    private bool _loaded, _busy;

    public RelocatePage()
    {
        InitializeComponent();
        Loaded += async (_, _) => { if (!_loaded) { _loaded = true; await LoadAsync(); } };
    }

    private async Task LoadAsync()
    {
        Summary.Text = Tr("Klasörler inceleniyor…");
        _items = await Task.Run(RelocateService.Candidates);
        Grid.ItemsSource = _items;

        var sysRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
        var drives = RelocateService.TargetDrives(sysRoot);
        DriveBox.ItemsSource = drives.Select(d => new KeyValuePair<string, string>(d.Name,
            Trf("{0} {1}— {2} boş", d.Name.TrimEnd('\\'), (string.IsNullOrEmpty(d.VolumeLabel) ? "" : d.VolumeLabel + " "), Fmt.Bytes(d.AvailableFreeSpace)))).ToList();
        DriveBox.SelectedIndex = 0;
        if (drives.Count == 0) Status.Text = Tr("Başka bir sabit sürücü bulunamadı; taşıma için ikinci bir disk ya da bölüm gerekir.");

        foreach (var c in _items)
        {
            var src = c.IsMoved ? c.Target : c.Source;
            c.Size = await Task.Run(() => Shell.FolderSize(src));
        }
        // Taşımaya değmeyecek kadar küçük (100 MB altı) klasörleri gizle; taşınmış olanlar her zaman görünür
        _items = _items.Where(c => c.IsMoved || c.Kind != RelocKind.Folder || c.Size < 0 || c.Size >= 100L << 20).ToList();
        Grid.ItemsSource = _items;
        var onC = _items.Where(c => !c.IsMoved && c.Kind == RelocKind.Folder && c.Source.StartsWith(sysRoot, StringComparison.OrdinalIgnoreCase)).ToList();
        Summary.Text = Trf("{0} üzerinde taşınabilecek {1} veri", Path.GetPathRoot(sysRoot)?.TrimEnd('\\'), Fmt.Bytes(onC.Sum(c => Math.Max(0, c.Size))));
        if (drives.Count > 0) Status.Text = Tr("Taşımadan önce ilgili programı kapat. Taşıma sırasında dosyalar önce kopyalanır, doğrulanır; ancak ondan sonra eski kopya silinir.");
    }

    private string? TargetRoot() => DriveBox.SelectedValue as string;

    private async void Move_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (Grid.SelectedItem is not RelocCandidate c) { Sys.Info(Tr("Önce listeden bir klasör seç.")); return; }
        var root = TargetRoot();
        if (root == null) return;
        var drive = new DriveInfo(root);

        switch (c.Kind)
        {
            case RelocKind.Docker:
                Sys.Info(Tr("Docker'ın diskini taşımak için:\n\nDocker Desktop > Settings > Resources > Advanced > Disk image location\n\nbölümünden ") +
                         Trf("{0} sürücüsünde bir klasör seç ve “Apply & restart”a bas. Docker diski kendisi taşır.", root.TrimEnd('\\')), "Docker");
                return;
            case RelocKind.Wsl:
            {
                var target = RelocateService.DefaultTarget(drive, c);
                if (!Sys.Confirm(Trf("“{0}” Linux dağıtımı {1} klasörüne taşınacak ({2}).\n\n", c.Distro, target, c.SizeText) +
                                 Tr("Önce tüm WSL dağıtımları kapatılır (açık Linux terminallerin kapanır). İşlem görünür bir pencerede çalışır.\n\nDevam edilsin mi?"), Tr("WSL taşı"))) return;
                RelocateService.MoveWslInConsole(c, target);
                Status.Text = Tr("WSL taşıması konsol penceresinde başladı. Bitince “Yenile” için sayfaya yeniden gir.");
                return;
            }
        }
        if (c.IsMoved) { Sys.Info(Tr("Bu klasör zaten taşınmış: ") + c.Target); return; }
        await DoMove(c.Source, RelocateService.DefaultTarget(drive, c), c.Name, c);
    }

    private async void Custom_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var root = TargetRoot();
        if (root == null) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Tr("Taşınacak klasörü seç") };
        if (dlg.ShowDialog() != true) return;
        var src = dlg.FolderName;
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (PathFilters.IsSystem(src) || src.StartsWith(winDir, StringComparison.OrdinalIgnoreCase) || Path.GetPathRoot(src) == src)
        {
            Sys.Info(Tr("Sistem klasörleri ve sürücü kökleri taşınamaz."));
            return;
        }
        if (src.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ||
            src.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase))
        {
            if (!Sys.Confirm(Tr("Program Files içindeki program klasörlerini taşımak bazı programların güncellenmesini bozabilir. Mümkünse programı kaldırıp D: sürücüsüne yeniden kur.\n\nYine de taşınsın mı?"), Tr("Dikkat")))
                return;
        }
        var c = new RelocCandidate { Name = Path.GetFileName(src), Source = src };
        await DoMove(src, RelocateService.DefaultTarget(new DriveInfo(root), c), c.Name, null);
    }

    private async Task DoMove(string source, string target, string name, RelocCandidate? c)
    {
        if (c != null)
        {
            var running = RelocateService.RunningBlockers(c);
            if (running.Count > 0)
            {
                Sys.Info(Trf("Önce şu programları kapat: {0}\n\nAçıkken dosyaları kullanımda olduğu için taşınamaz.", string.Join(", ", running)));
                return;
            }
        }
        if (!Sys.Confirm(Trf("“{0}” taşınacak:\n\n{1}\n→ {2}\n\nEski yerine bir bağlantı bırakılır; programlar eskisi gibi çalışır. Büyük klasörlerde bu işlem uzun sürebilir.\n\nDevam edilsin mi?", name, source, target), Tr("Klasörü taşı")))
            return;
        _busy = true; MoveBtn.IsEnabled = false;
        try
        {
            var err = await Task.Run(() => RelocateService.Move(source, target, s => Dispatcher.Invoke(() => Status.Text = s)));
            if (err != null) { Status.Text = Tr("Taşınamadı."); Sys.Info(err, Tr("Taşınamadı")); }
            else Status.Text = Trf("✓ {0} taşındı → {1}", name, target);
        }
        finally { _busy = false; MoveBtn.IsEnabled = true; }
        await LoadAsync();
    }

    private async void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (Grid.SelectedItem is not RelocCandidate { IsMoved: true } c) { Sys.Info(Tr("Önce listeden taşınmış (→ ile gösterilen) bir klasör seç. Kendi seçtiğin klasörleri İşlem Geçmişi'nden geri alabilirsin.")); return; }
        if (!Sys.Confirm(Trf("“{0}” eski yerine geri taşınsın mı?\n\n{1}\n→ {2}", c.Name, c.Target, c.Source), Tr("Geri taşı"))) return;
        _busy = true;
        Status.Text = Tr("Geri taşınıyor…");
        var err = await Task.Run(() => RelocateService.MoveBack(c.Source, c.Target));
        _busy = false;
        Status.Text = err == null ? Trf("✓ {0} eski yerine geri taşındı.", c.Name) : Tr("Geri taşınamadı.");
        if (err != null) Sys.Info(err);
        await LoadAsync();
    }
}
