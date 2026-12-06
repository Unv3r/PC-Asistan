using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

public partial class TweaksPage : UserControl
{
    private readonly HashSet<TweakEffect> _pending = new();

    public TweaksPage()
    {
        InitializeComponent();
        AdminBar.Visibility = Sys.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
        Build();
        // Changes undone from Action History should show here too
        ActionLog.Changed += () => Dispatcher.BeginInvoke(() => { if (IsLoaded) Build(); });
    }

    private Brush B(string key) => (Brush)FindResource(key);

    private readonly Dictionary<string, FrameworkElement> _rows = new();

    /// <summary>Scrolls to a tweak and flashes it (used by the search box).</summary>
    public void Highlight(string id)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (!_rows.TryGetValue(id, out var row)) return;
            row.BringIntoView();
            var target = row as Panel ?? (row as Border)?.Child as Panel;
            if (target == null) return;
            target.Background = B("AccentSoft");
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            timer.Tick += (_, _) => { timer.Stop(); target.Background = null; };
            timer.Start();
        });
    }

    private void Build()
    {
        Groups.Children.Clear();
        _rows.Clear();
        var tweaks = TweakService.All().Where(t => t.Supported).ToList();
        foreach (var g in TweakService.GroupOrder)
        {
            var items = tweaks.Where(t => t.Group == g).ToList();
            if (items.Count == 0) continue;
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = g.ToUpper(Loc.Culture), Style = (Style)FindResource("CardTitle") });
            for (int i = 0; i < items.Count; i++)
            {
                var row = Row(items[i], i < items.Count - 1);
                _rows[items[i].Id] = row;
                panel.Children.Add(row);
            }
            Groups.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = panel });
        }
    }

    private FrameworkElement Row(Tweak t, bool separator)
    {
        bool on = TweakService.IsOn(t);
        bool locked = t.NeedsAdmin && !Sys.IsAdmin;

        var grid = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        var head = new WrapPanel();
        head.Children.Add(new TextBlock
        {
            Text = t.Title, Foreground = B("TextPrimary"), FontSize = 14, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 2), VerticalAlignment = VerticalAlignment.Center
        });
        if (t.NeedsAdmin) head.Children.Add(Pill(Tr("Yönetici"), "TextSecondary", Tr("Tüm bilgisayarı etkiler ya da Windows ilkesi olarak yazılır."), ""));
        if (t.Caution) head.Children.Add(Pill(Tr("Dikkat"), "Warn", Tr("Etkisini okuyarak değiştir; yine de geri alınabilir.")));
        var when = t.Effect switch
        {
            TweakEffect.Explorer => Tr("Gezgin yeniden başlayınca"),
            TweakEffect.SignOut => Tr("Oturum kapatıp açınca"),
            TweakEffect.Restart => Tr("Yeniden başlatınca"),
            _ => null
        };
        if (when != null) head.Children.Add(Pill(when, "TextSecondary", Tr("Değişiklik ne zaman geçerli olur")));
        left.Children.Add(head);
        left.Children.Add(new TextBlock { Text = t.Description, Style = (Style)FindResource("Muted"), Margin = new Thickness(0, 2, 0, 0) });

        // "What changes?" — the actual registry values, for the curious
        var details = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"), FontSize = 11, Foreground = B("TextSecondary"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed
        };
        foreach (var v in t.Values)
        {
            if (details.Inlines.Count > 0) details.Inlines.Add(new LineBreak());
            details.Inlines.Add(new Run($"{v.Path}\\{(v.Name.Length == 0 ? Tr("(Varsayılan)") : v.Name)}") { Foreground = B("TextPrimary") });
            details.Inlines.Add(new LineBreak());
            details.Inlines.Add(new Run("   " + Trf("şu an: {0}   ·   açık: {1}   ·   kapalı: {2}",
                TweakService.Show(TweakService.Read(v)), TweakService.Show(v.On),
                t.OffDeleteKey != null ? Tr("(anahtar silinir)") : TweakService.Show(v.Off))));
        }
        var link = new Hyperlink(new Run(Tr("Ne değişiyor?"))) { Foreground = B("Accent"), TextDecorations = null };
        link.Click += (_, _) => details.Visibility = details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        left.Children.Add(new TextBlock(link) { FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
        left.Children.Add(details);
        grid.Children.Add(left);

        var toggle = new ToggleButton
        {
            IsChecked = on, Content = on ? Tr("Açık") : Tr("Kapalı"), Width = 90, VerticalAlignment = VerticalAlignment.Top,
            IsEnabled = !locked, ToolTip = locked ? Tr("Yönetici modu gerekir") : Tr("Açmak / kapatmak için tıkla")
        };
        ToolTipService.SetShowOnDisabled(toggle, true);
        toggle.Click += (_, _) => Toggle(t, toggle);
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        if (!separator) return grid;
        return new Border { BorderBrush = B("CardBorder"), BorderThickness = new Thickness(0, 0, 0, 1), Child = grid };
    }

    private Border Pill(string text, string brush, string tip, string? icon = null)
    {
        var tb = new TextBlock { FontSize = 11, Foreground = B(brush) };
        if (icon != null) tb.Inlines.Add(new Run(icon + " ") { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10 });
        tb.Inlines.Add(new Run(text));
        return new Border
        {
            Background = B("Track"), CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2),
            Margin = new Thickness(0, 0, 6, 2), VerticalAlignment = VerticalAlignment.Center, ToolTip = tip, Child = tb
        };
    }

    private void Toggle(Tweak t, ToggleButton toggle)
    {
        bool on = toggle.IsChecked == true;
        if (t.Caution && on && !Sys.Confirm(t.Title + "\n\n" + t.Description + "\n\n" + Tr("Devam edilsin mi?"), Tr("İnce Ayarlar")))
        {
            toggle.IsChecked = false;
            return;
        }
        var err = TweakService.Set(t, on);
        if (err != null)
        {
            toggle.IsChecked = !on;
            Sys.Info(err, Tr("İnce Ayarlar"));
            return;
        }
        if (t.Effect != TweakEffect.Immediate) _pending.Add(t.Effect);
        ShowPending();
        Build();   // refresh "current value" details and states
    }

    private void ShowPending()
    {
        if (_pending.Count == 0) { PendingBar.Visibility = Visibility.Collapsed; return; }
        var parts = new List<string>();
        if (_pending.Contains(TweakEffect.Explorer)) parts.Add(Tr("Bazı değişiklikler Dosya Gezgini (görev çubuğu) yeniden başlayınca görünür. Açık klasör pencereleri kapanır, dosyalarına bir şey olmaz."));
        if (_pending.Contains(TweakEffect.SignOut)) parts.Add(Tr("Bazıları oturumu kapatıp açınca geçerli olur."));
        if (_pending.Contains(TweakEffect.Restart)) parts.Add(Tr("Bazıları bilgisayar yeniden başlatılınca geçerli olur."));
        PendingText.Text = string.Join(" ", parts);
        ExplorerBtn.Visibility = _pending.Contains(TweakEffect.Explorer) ? Visibility.Visible : Visibility.Collapsed;
        PendingBar.Visibility = Visibility.Visible;
    }

    private async void Explorer_Click(object sender, RoutedEventArgs e)
    {
        ExplorerBtn.IsEnabled = false;
        await Task.Run(TweakService.RestartExplorer);
        ExplorerBtn.IsEnabled = true;
        _pending.Remove(TweakEffect.Explorer);
        ShowPending();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Build();

    private void Admin_Click(object sender, RoutedEventArgs e) => Sys.RestartAsAdmin();

    private void Backups_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(TweakService.BackupDir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{TweakService.BackupDir}\"") { UseShellExecute = true });
    }
}
