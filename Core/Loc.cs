using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;

namespace PCAsistan.Core;

/// <summary>
/// Localization. Source strings in the code are Turkish and double as lookup keys:
/// <c>Tr("Türkçe metin")</c> returns the translation for the current language, falling back to the original.
/// Translations live in <c>Lang/&lt;code&gt;.json</c> (embedded) as { "Turkish source": "translation" }.
/// Text written directly in XAML is translated automatically when each element loads (see <see cref="Install"/>).
/// </summary>
public static class Loc
{
    public static readonly (string Code, string Name)[] Languages = { ("tr", "Türkçe"), ("en", "English") };

    private static Dictionary<string, string>? _map;
    private static Dictionary<string, string>? _loose;
    private static string? _lang;

    /// <summary>Active language code ("tr" or "en").</summary>
    public static string Lang => _lang ??= Resolve(AppSettings.Current.Language);

    /// <summary>Forces a language for this run only (command line: --lang=en). Must be called before any text is translated.</summary>
    public static void Override(string code)
    {
        if (Languages.Any(l => l.Code == code)) { _lang = code; _map = null; }
    }

    public static bool IsTurkish => Lang == "tr";

    /// <summary>Culture used for day/month names written by the app.</summary>
    public static CultureInfo Culture => IsTurkish ? new CultureInfo("tr-TR")
        : CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "tr" ? new CultureInfo("en-US") : CultureInfo.CurrentCulture;

    public static string Resolve(string? setting)
    {
        if (!string.IsNullOrEmpty(setting) && setting != "auto" && Languages.Any(l => l.Code == setting)) return setting;
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
    }

    private static Dictionary<string, string> Map
    {
        get
        {
            if (_map != null) return _map;
            _map = new Dictionary<string, string>(StringComparer.Ordinal);
            _loose = new Dictionary<string, string>(StringComparer.Ordinal);
            if (IsTurkish) return _map;
            try
            {
                using var s = typeof(Loc).Assembly.GetManifestResourceStream($"PCAsistan.Lang.{Lang}.json");
                if (s != null)
                {
                    _map = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? _map;
                    foreach (var (k, v) in _map) _loose.TryAdd(Squash(k), v);
                }
            }
            catch { }
            return _map;
        }
    }

    private static string Squash(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    /// <summary>Translates a Turkish source string.</summary>
    public static string Tr(string text)
    {
        if (IsTurkish || string.IsNullOrEmpty(text)) return text;
        return Map.TryGetValue(text, out var t) ? t : text;
    }

    /// <summary>Translates a Turkish composite format string, then formats it.</summary>
    public static string Trf(string format, params object?[] args)
    {
        var f = Tr(format);
        try { return string.Format(CultureInfo.CurrentCulture, f, args); }
        catch (FormatException) { return string.Format(CultureInfo.CurrentCulture, format, args); }
    }

    // ---------------- XAML ----------------

    /// <summary>
    /// Sets the culture to match the language and starts translating XAML text.
    /// WPF only raises Loaded on elements that have instance handlers, so windows and pages are walked
    /// explicitly (<see cref="Translate"/>) and items generated later by ItemsControls are caught through their generators.
    /// </summary>
    public static void Install()
    {
        var c = Culture;
        if (c.Name != CultureInfo.CurrentCulture.Name)
        {
            CultureInfo.DefaultThreadCurrentCulture = c;
            CultureInfo.CurrentCulture = c;
        }
        if (IsTurkish) return;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Translate(s as DependencyObject)), true);
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Translate(s as DependencyObject)), true);
        EventManager.RegisterClassHandler(typeof(Expander), Expander.ExpandedEvent, new RoutedEventHandler((s, _) => Later(s as DependencyObject)), true);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ItemContainerGenerator, object> _hooked = new();

    /// <summary>Translates the static text of an element and everything under it (logical and visual tree).</summary>
    public static void Translate(DependencyObject? root)
    {
        if (root == null || IsTurkish) return;
        var seen = new HashSet<DependencyObject>();
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var o = stack.Pop();
            if (!seen.Add(o)) continue;
            try { Apply(o); } catch { }
            if (o is ItemsControl ic) Hook(ic);
            if (o is FrameworkElement { ContextMenu: { } cm }) stack.Push(cm);
            foreach (var child in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().ToList()) stack.Push(child);
            if (o is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D)
            {
                int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(o);
                for (int i = 0; i < n; i++) stack.Push(System.Windows.Media.VisualTreeHelper.GetChild(o, i));
            }
        }
    }

    /// <summary>Translates after layout, when templates and generated items exist.</summary>
    public static void Later(DependencyObject? o)
    {
        if (o == null || IsTurkish) return;
        o.Dispatcher.BeginInvoke(() => Translate(o), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Hooks a page or window so it is translated now and again once it has loaded.</summary>
    public static void Attach(FrameworkElement fe)
    {
        if (IsTurkish) return;
        Translate(fe);
        fe.Loaded += (_, _) => Translate(fe);
    }

    private static void Hook(ItemsControl ic)
    {
        var g = ic.ItemContainerGenerator;
        if (_hooked.TryGetValue(g, out _)) return;
        _hooked.Add(g, ic);
        g.StatusChanged += (_, _) => { if (g.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated) Later(ic); };
        if (ic is DataGrid dg) dg.LoadingRow += (_, e) => Later(e.Row);
    }

    /// <summary>The translation of a Turkish source string, or null (also null in Turkish).</summary>
    public static string? Find(string s) => IsTurkish || string.IsNullOrEmpty(s) ? null : Lookup(s);

    private static string? Lookup(string s)
    {
        if (Map.TryGetValue(s, out var t)) return t;
        return _loose != null && _loose.TryGetValue(Squash(s), out t) ? t : null;
    }

    private static void Set(DependencyObject o, DependencyProperty p)
    {
        // Text written inside a DataTemplate is not a local value, it comes from the template
        var v = o.ReadLocalValue(p);
        if (v == DependencyProperty.UnsetValue && DependencyPropertyHelper.GetValueSource(o, p).BaseValueSource == BaseValueSource.ParentTemplate) v = o.GetValue(p);
        if (v is string s && s.Length > 0 && Lookup(s) is string t) o.SetValue(p, t);
    }

    private static void Apply(DependencyObject? o)
    {
        switch (o)
        {
            case null: return;
            case TextBlock tb:
                if (tb.ReadLocalValue(TextBlock.TextProperty) is string || DependencyPropertyHelper.GetValueSource(tb, TextBlock.TextProperty).BaseValueSource == BaseValueSource.ParentTemplate && BindingOperations.GetBindingBase(tb, TextBlock.TextProperty) == null) Set(tb, TextBlock.TextProperty);
                else if (BindingOperations.GetBinding(tb, TextBlock.TextProperty) is { StringFormat: { Length: > 0 } sf } b && Lookup(sf) is string tf)
                    BindingOperations.SetBinding(tb, TextBlock.TextProperty, Reformat(b, tf));
                else foreach (var r in Runs(tb.Inlines).ToList()) Set(r, Run.TextProperty);   // ToList: changing a Run invalidates the enumerator
                break;
            case HeaderedContentControl hc:
                Set(hc, HeaderedContentControl.HeaderProperty); Set(hc, ContentControl.ContentProperty); break;
            case HeaderedItemsControl hi:
                Set(hi, HeaderedItemsControl.HeaderProperty); break;
            case Window w:
                Set(w, Window.TitleProperty); break;
            case ContentControl cc:
                Set(cc, ContentControl.ContentProperty); break;
            case DataGrid dg:
                foreach (var c in dg.Columns)
                {
                    if (c.Header is string h && Lookup(h) is string t) c.Header = t;
                    if (c is DataGridBoundColumn { Binding: Binding { StringFormat: { Length: > 0 } sf } b } bc && Lookup(sf) is string tf) bc.Binding = Reformat(b, tf);
                }
                break;
            case TextBox tbx:
                if (tbx.Tag is string) Set(tbx, FrameworkElement.TagProperty);
                break;
        }
        if (o is FrameworkElement fe) Set(fe, FrameworkElement.ToolTipProperty);
    }

    private static Binding Reformat(Binding b, string format) => new(b.Path?.Path)
    {
        StringFormat = format, Mode = b.Mode, Converter = b.Converter, ConverterParameter = b.ConverterParameter,
        FallbackValue = b.FallbackValue, TargetNullValue = b.TargetNullValue,
    };

    private static IEnumerable<Run> Runs(InlineCollection inlines)
    {
        foreach (var i in inlines)
        {
            if (i is Run r) yield return r;
            else if (i is Span sp) foreach (var x in Runs(sp.Inlines)) yield return x;
        }
    }
}
