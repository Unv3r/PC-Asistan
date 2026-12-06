using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>An action button on a findings page (works on the selected rows, or on nothing).</summary>
public class FindingAction
{
    public string Label { get; init; } = "";
    public bool Danger { get; init; }
    public bool Accent { get; init; }
    public bool NeedsSelection { get; init; } = true;
    /// <summary>Confirmation text for the selected rows; null = no confirmation.</summary>
    public Func<List<Finding>, string?>? Confirm { get; init; }
    public Func<List<Finding>, FixResult> Run { get; init; } = _ => new FixResult(0, new());
}

/// <summary>
/// Reusable scan → list → act page used by the PATH, context menu, driver store, problem history and broken entries pages.
/// Built in code so each page only supplies its scanner and actions.
/// </summary>
public class FindingsView : UserControl
{
    private readonly Func<Action<string>, List<Finding>> _scan;
    private readonly List<FindingAction> _actions;
    private readonly bool _selectable;
    private List<Finding> _items = new();
    private bool _busy;

    private readonly TextBlock _summary = new();
    private readonly TextBlock _status = new();
    private readonly Button _scanBtn = new();
    private readonly List<(FindingAction action, Button button)> _buttons = new();
    private readonly ContentControl _extra = new();
    private readonly DataGrid _grid = new();
    private readonly TextBox _filter = new();

    /// <summary>Optional panel shown above the list after each scan (e.g. PATH shadowing, stability summary).</summary>
    public Func<List<Finding>, FrameworkElement?>? Extra { get; init; }
    /// <summary>Sentence for the summary line; default "{n} bulgu · {m} seçili".</summary>
    public Func<List<Finding>, string>? SummaryText { get; init; }
    /// <summary>Scan once the page is first shown.</summary>
    public bool AutoScan { get; init; } = true;

    public FindingsView(string title, string subtitle, Func<Action<string>, List<Finding>> scan, IEnumerable<FindingAction> actions,
        string? footer = null, bool showSize = false, string? whenHeader = null, bool selectable = true, string kindHeader = "Tür",
        string reasonHeader = "Durum", bool showLocation = true, bool needsAdminNote = true, string stateHeader = "")
    {
        _scan = scan;
        _actions = actions.ToList();
        _selectable = selectable;

        var root = new Grid { Margin = new Thickness(28, 24, 16, 16) };
        for (int i = 0; i < 6; i++)
            root.RowDefinitions.Add(new RowDefinition { Height = i == 4 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

        // Title
        var head = new StackPanel();
        head.Children.Add(new TextBlock { Text = title, Style = S("PageTitle") });
        head.Children.Add(new TextBlock { Text = subtitle, Style = S("PageSubtitle") });
        root.Children.Add(head);

        // Admin note
        if (needsAdminNote && !Sys.IsAdmin)
        {
            var adminBtn = new Button { Content = Tr("Yönetici olarak aç"), Style = S("AccentBtn"), VerticalAlignment = VerticalAlignment.Center };
            adminBtn.Click += (_, _) => Sys.RestartAsAdmin();
            DockPanel.SetDock(adminBtn, Dock.Right);
            var dp = new DockPanel();
            dp.Children.Add(adminBtn);
            dp.Children.Add(new TextBlock
            {
                Text = Tr("Sınırlı modda bazı kayıtlar görünmez ya da değiştirilemez. Tam tarama ve düzeltme için yönetici modu gerekir."),
                Style = S("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0)
            });
            var adminCard = new Border { Style = S("Card"), Child = dp };
            Grid.SetRow(adminCard, 1);
            root.Children.Add(adminCard);
        }

        // Summary + buttons
        var bar = new DockPanel();
        var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(btns, Dock.Right);
        _scanBtn.Content = Tr("Tara");
        _scanBtn.Style = S("PlainBtn");
        _scanBtn.Click += async (_, _) => await ScanAsync();
        btns.Children.Add(_scanBtn);
        foreach (var a in _actions)
        {
            var b = new Button { Content = a.Label, Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
            if (a.Danger) b.Style = S("DangerBtn");
            else if (a.Accent) b.Style = S("AccentBtn");
            b.Click += async (_, _) => await RunAsync(a);
            _buttons.Add((a, b));
            btns.Children.Add(b);
        }
        bar.Children.Add(btns);
        var texts = new StackPanel();
        _summary.Text = Tr("Henüz taranmadı.");
        _summary.Foreground = (Brush)FindResource("TextPrimary");
        _summary.FontWeight = FontWeights.SemiBold;
        _summary.FontSize = 15;
        _summary.TextWrapping = TextWrapping.Wrap;
        _status.Style = S("Muted");
        _status.Margin = new Thickness(0, 4, 0, 0);
        texts.Children.Add(_summary);
        texts.Children.Add(_status);
        bar.Children.Add(texts);
        var barCard = new Border { Style = S("Card"), Child = bar };
        Grid.SetRow(barCard, 2);
        root.Children.Add(barCard);

        Grid.SetRow(_extra, 3);
        root.Children.Add(_extra);

        // List
        var listPanel = new DockPanel();
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(tools, Dock.Top);
        if (_selectable)
        {
            var all = new Button { Content = Tr("Tümünü seç") };
            all.Click += (_, _) => { foreach (var i in Visible()) i.Selected = true; UpdateSummary(); };
            var none = new Button { Content = Tr("Seçimi temizle"), Margin = new Thickness(8, 0, 0, 0) };
            none.Click += (_, _) => { foreach (var i in _items) i.Selected = false; UpdateSummary(); };
            tools.Children.Add(all);
            tools.Children.Add(none);
        }
        tools.Children.Add(new TextBlock { Text = Tr("Ara:"), Style = S("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(_selectable ? 16 : 0, 0, 6, 0) });
        _filter.Width = 220;
        _filter.VerticalContentAlignment = VerticalAlignment.Center;
        _filter.TextChanged += (_, _) => ApplyFilter();
        tools.Children.Add(_filter);
        listPanel.Children.Add(tools);

        _grid.IsReadOnly = false;
        _grid.CanUserSortColumns = true;
        if (_selectable)
        {
            var cb = new FrameworkElementFactory(typeof(CheckBox));
            cb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding(nameof(Finding.Selected)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, Mode = BindingMode.TwoWay });
            cb.SetBinding(IsEnabledProperty, new Binding(nameof(Finding.Actionable)));
            cb.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cb.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, _) => UpdateSummary()));
            _grid.Columns.Add(new DataGridTemplateColumn { Header = Tr("Seç"), Width = 64, CellTemplate = new DataTemplate { VisualTree = cb } });
        }
        _grid.Columns.Add(Col(Tr("Ad"), nameof(Finding.Name), new DataGridLength(1.3, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Col(Tr(kindHeader), nameof(Finding.KindText), new DataGridLength(150)));
        _grid.Columns.Add(Col(Tr(reasonHeader), nameof(Finding.Reason), new DataGridLength(2, DataGridLengthUnitType.Star)));
        if (showSize) _grid.Columns.Add(Col(Tr("Boyut"), nameof(Finding.SizeText), new DataGridLength(90), nameof(Finding.SizeSort)));
        if (whenHeader != null) _grid.Columns.Add(Col(Tr(whenHeader), nameof(Finding.WhenText), new DataGridLength(125), nameof(Finding.WhenSort)));
        if (showLocation) _grid.Columns.Add(Col(Tr("Konum"), nameof(Finding.Location), new DataGridLength(1.6, DataGridLengthUnitType.Star)));
        _grid.Columns.Add(Col(stateHeader.Length > 0 ? Tr(stateHeader) : "", nameof(Finding.State), new DataGridLength(stateHeader.Length > 0 ? 150 : 110)));
        listPanel.Children.Add(_grid);
        var listCard = new Border { Style = S("Card"), Child = listPanel };
        Grid.SetRow(listCard, 4);
        root.Children.Add(listCard);

        if (footer != null)
        {
            var f = new TextBlock { Text = footer, Style = S("Muted"), Margin = new Thickness(0, 0, 12, 0), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(f, 5);
            root.Children.Add(f);
        }
        Content = root;

        bool first = true;
        Loaded += async (_, _) => { if (first && AutoScan) { first = false; await ScanAsync(); } };
    }

    private Style S(string key) => (Style)FindResource(key);

    private static DataGridTextColumn Col(string header, string path, DataGridLength width, string? sort = null) => new()
    {
        Header = header, Binding = new Binding(path), Width = width, IsReadOnly = true, SortMemberPath = sort ?? path,
        ElementStyle = new Style(typeof(TextBlock))
        {
            Setters =
            {
                new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis),
                new Setter(VerticalAlignmentProperty, VerticalAlignment.Center),
                new Setter(ToolTipProperty, new Binding(path))
            }
        }
    };

    private IEnumerable<Finding> Visible()
    {
        var q = _filter.Text.Trim();
        return q.Length == 0 ? _items : _items.Where(i =>
            i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Location.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            i.Reason.Contains(q, StringComparison.OrdinalIgnoreCase) || i.KindText.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    private void ApplyFilter() => _grid.ItemsSource = Visible().ToList();

    public async Task ScanAsync()
    {
        if (_busy) return;
        _busy = true;
        SetEnabled(false);
        _summary.Text = Tr("Taranıyor…");
        try
        {
            var progress = new Progress<string>(s => _status.Text = s);
            _items = await Task.Run(() => _scan(((IProgress<string>)progress).Report));
            _status.Text = "";
            _extra.Content = Extra?.Invoke(_items);
            ApplyFilter();
        }
        catch (Exception ex)
        {
            _items = new();
            _grid.ItemsSource = null;
            _status.Text = Tr("Taranamadı: ") + ex.Message;
        }
        finally
        {
            _busy = false;
            SetEnabled(true);
            UpdateSummary();
        }
    }

    private void SetEnabled(bool on)
    {
        _scanBtn.IsEnabled = on;
        foreach (var (_, b) in _buttons) b.IsEnabled = on;
    }

    private void UpdateSummary()
    {
        if (_busy) return;
        int sel = _items.Count(i => i.Selected);
        _summary.Text = SummaryText?.Invoke(_items) ?? (_items.Count == 0
            ? Tr("✓ Sorun bulunamadı.")
            : _selectable ? Trf("{0} kayıt · {1} seçili", _items.Count, sel) : Trf("{0} kayıt", _items.Count));
        foreach (var (a, b) in _buttons) b.IsEnabled = !a.NeedsSelection || sel > 0;
    }

    private async Task RunAsync(FindingAction a)
    {
        var sel = _items.Where(i => i.Selected).ToList();
        if (a.NeedsSelection && sel.Count == 0) return;
        if (a.Confirm?.Invoke(sel) is string msg && !Sys.Confirm(msg, a.Label)) return;
        _busy = true;
        SetEnabled(false);
        _status.Text = Tr("Uygulanıyor…");
        FixResult r;
        try { r = await Task.Run(() => a.Run(sel)); }
        catch (Exception ex) { r = new FixResult(0, new() { ex.Message }); }
        _busy = false;
        await ScanAsync();
        _status.Text = r.Message ?? (r.Done > 0 ? Trf("✓ {0} kayıt işlendi. İşlem Geçmişi'nden geri alınabilir.", r.Done) : "");
        if (r.Errors.Count > 0) Sys.Info(string.Join("\n", r.Errors.Take(15)) + (r.Errors.Count > 15 ? "\n…" : ""), a.Label);
    }
}
