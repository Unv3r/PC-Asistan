using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>
/// The list part of a troubleshooter: runs the checks, shows each with a coloured mark, and a one-click fix next to the ones
/// that have one. After a fix the checks run again so the user sees whether it helped.
/// </summary>
public class CheckList : StackPanel
{
    private readonly Func<List<Diag>> _checks;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _verdict = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    private bool _busy;

    /// <summary>Called after every run (e.g. so the page can refresh its own lists).</summary>
    public event Action<List<Diag>>? Done;
    /// <summary>Text shown before the first run.</summary>
    public string Idle { get; init; } = "";
    /// <summary>Show the passing checks too (otherwise only the problems and a summary).</summary>
    public bool ShowOk { get; init; } = true;

    private static Brush B(string k) => Ui.Br(k);

    public CheckList(Func<List<Diag>> checks)
    {
        _checks = checks;
        Children.Add(_rows);
        Children.Add(_verdict);
        Children.Add(_result);
        Loaded += (_, _) => { if (_rows.Children.Count == 0 && Idle.Length > 0) _rows.Children.Add(Ui.Muted(Idle)); };
    }

    public bool Busy => _busy;

    public async Task Run()
    {
        if (_busy) return;
        _busy = true;
        _rows.Children.Clear();
        _rows.Children.Add(Ui.Muted(Tr("Kontrol ediliyor…")));
        _verdict.Text = "";
        List<Diag> list;
        try { list = await Task.Run(_checks); }
        catch (Exception ex) { list = new() { new Diag(Tr("Kontrol"), HopState.Bad, ex.Message) }; }
        finally { _busy = false; }
        Show(list);
        Done?.Invoke(list);
    }

    private void Show(List<Diag> list)
    {
        _rows.Children.Clear();
        int bad = list.Count(d => d.State == HopState.Bad), warn = list.Count(d => d.State == HopState.Warn);
        var shown = ShowOk ? list : list.Where(d => d.State is HopState.Bad or HopState.Warn).ToList();
        for (int i = 0; i < shown.Count; i++) _rows.Children.Add(Row(shown[i], i < shown.Count - 1));
        if (bad + warn == 0)
        {
            _verdict.Text = Tr("✓ Sorun bulunmadı.");
            _verdict.Foreground = B("Good");
        }
        else
        {
            int fixable = list.Count(d => d.State is HopState.Bad or HopState.Warn && d.Fix != null);
            _verdict.Text = (bad > 0 ? Trf("{0} sorun", bad) : "") + (bad > 0 && warn > 0 ? " · " : "") + (warn > 0 ? Trf("{0} uyarı", warn) : "")
                + (fixable > 0 ? Trf(" · {0} tanesi tek tıkla düzeltilebilir", fixable) : "");
            _verdict.Foreground = B(bad > 0 ? "Bad" : "Warn");
        }
    }

    private UIElement Row(Diag d, bool sep)
    {
        var row = new DockPanel { Margin = new Thickness(0, 8, 0, 8) };
        if (d.Fix is DiagFix f && (d.State is HopState.Bad or HopState.Warn || ShowOk))
        {
            bool problem = d.State is HopState.Bad or HopState.Warn;
            var b = new Button { Content = f.Label, MinWidth = 90, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), IsEnabled = !f.Admin || Sys.IsAdmin };
            if (problem) b.Style = Ui.St("AccentBtn");
            if (f.Admin && !Sys.IsAdmin) { b.ToolTip = Tr("Yönetici modu gerekir (sol alttaki “Yönetici olarak aç”)."); ToolTipService.SetShowOnDisabled(b, true); }
            b.Click += async (_, _) => await Fix(f);
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
        }
        var br = d.State switch { HopState.Bad => B("Bad"), HopState.Warn => B("Warn"), HopState.Ok => B("Good"), _ => B("TextSecondary") };
        row.Children.Add(new TextBlock
        {
            Text = d.State switch { HopState.Ok => "", HopState.Skipped => "", HopState.Bad => "", _ => "" },
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), Foreground = br, FontSize = 16, Width = 30, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0)
        });
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = B("TextSecondary"), VerticalAlignment = VerticalAlignment.Center };
        t.Inlines.Add(new Run(d.Title) { Foreground = B("TextPrimary"), FontWeight = FontWeights.SemiBold });
        if (d.Detail.Length > 0) { t.Inlines.Add(new LineBreak()); t.Inlines.Add(new Run(d.Detail)); }
        row.Children.Add(t);
        if (!sep) return row;
        return new StackPanel { Children = { row, new Rectangle { Height = 1, Fill = B("CardBorder") } } };
    }

    private async Task Fix(DiagFix f)
    {
        if (_busy) return;
        if (f.Admin && !Sys.IsAdmin) return;
        if (f.Confirm != null && !Sys.Confirm(f.Confirm)) return;
        _busy = true;
        _result.Visibility = Visibility.Visible;
        _result.Text = Trf("{0}…", f.Label);
        _result.Foreground = B("Accent");
        string msg;
        try { msg = await Task.Run(f.Run); }
        catch (Exception ex) { msg = "✗ " + ex.Message; }
        _busy = false;
        await Run();
        _result.Text = msg;
        _result.Foreground = B(msg.StartsWith("✓") ? "Good" : msg.StartsWith("✗") ? "Bad" : "TextPrimary");
    }
}
