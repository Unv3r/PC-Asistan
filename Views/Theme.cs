using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>
/// Dark and light colours. Every colour of the app comes from these resource keys: switching the theme
/// swaps the brushes (XAML refers to them with DynamicResource, so the window updates at once) and raises
/// <see cref="Changed"/> so the main window rebuilds the pages that read colours in code.
/// </summary>
public static class Theme
{
    public static event Action? Changed;
    public static bool IsDark => Pal.Dark;

    /// <summary>"system" (follow Windows), "dark" or "light".</summary>
    public static readonly string[] Modes = { "system", "dark", "light" };

    private static readonly (string key, string dark, string light)[] Palette =
    {
        ("WindowBg",      "#111318", "#E4E6EA"),
        ("SidebarBg",     "#16181F", "#DCDFE4"),
        ("CardBg",        "#1B1E26", "#EFF0F3"),
        ("CardBorder",    "#282C36", "#CED2D9"),
        ("SubtleBg",      "#22252F", "#E6E8EC"),
        ("TextPrimary",   "#ECEEF3", "#22262D"),
        ("TextSecondary", "#9AA0AE", "#565D6A"),
        ("TextTertiary",  "#6B7180", "#8A909C"),
        ("Accent",        "#4F8CFF", "#2B6BE6"),
        ("AccentSoft",    "#264F8CFF", "#1A2B6BE6"),
        ("Hover",         "#12FFFFFF", "#0B000000"),
        ("Good",          "#3DD68C", "#12895A"),
        ("Warn",          "#F5B83D", "#A36A00"),
        ("Bad",           "#FF5D6C", "#D02F3E"),
        ("Orange",        "#FF8A4C", "#C4531A"),
        ("Purple",        "#BA8CFF", "#7347D6"),
        ("GoodSoft",      "#1F3DD68C", "#1A12895A"),
        ("WarnSoft",      "#1FF5B83D", "#24F5B83D"),
        ("BadSoft",       "#1FFF5D6C", "#16D02F3E"),
        ("Track",         "#2A2E39", "#D5D9DF"),
        ("ChartGrid",     "#24FFFFFF", "#16000000"),
    };

    private static bool _watching;
    private static string? _override;

    /// <summary>The chosen mode ("system", "dark", "light").</summary>
    public static string Mode => _override ?? AppSettings.Current.Theme;

    /// <summary>--theme=dark|light|system: used for this run only, nothing is saved (also for tests).</summary>
    public static void Override(string mode) { if (Modes.Contains(mode)) _override = mode; }

    /// <summary>Applies the saved theme; call once before the first window opens.</summary>
    public static void Init()
    {
        Apply(Resolve(Mode), initial: true);
        if (_watching) return;
        _watching = true;
        // Windows 11's font (falls back to Segoe UI on Windows 10)
        var font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        foreach (var t in new[] { typeof(Window), typeof(System.Windows.Controls.ToolTip), typeof(System.Windows.Controls.ContextMenu) })
            try { System.Windows.Controls.Control.FontFamilyProperty.OverrideMetadata(t, new FrameworkPropertyMetadata(font, FrameworkPropertyMetadataOptions.Inherits)); } catch { }
        // Title bars follow the theme (the window's own colours come from the resources)
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => { if (s is Window w) { TitleBar(w); w.Dispatcher.BeginInvoke(() => TitleBar(w), System.Windows.Threading.DispatcherPriority.ContextIdle); } }), true);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color && Mode == "system")
                Application.Current?.Dispatcher.BeginInvoke(() => Apply(Resolve("system")));
        };
    }

    public static bool Resolve(string mode) => mode switch { "dark" => true, "light" => false, _ => SystemDark() };

    /// <summary>Whether Windows uses dark mode for apps.</summary>
    public static bool SystemDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is not int v || v == 0;
        }
        catch { return true; }
    }

    /// <summary>Saves and applies a theme mode chosen in the settings.</summary>
    public static void Set(string mode)
    {
        if (_override != null) _override = mode;
        else if (AppSettings.Current is var s && s.Theme != mode) { s.Theme = mode; s.Save(); }
        Apply(Resolve(mode));
    }

    private static void Apply(bool dark, bool initial = false)
    {
        if (!initial && dark == Pal.Dark) return;
        Pal.Dark = dark;
        var app = Application.Current;
        if (app == null) return;
#pragma warning disable WPF0001
        app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        var r = app.Resources;
        foreach (var (key, d, l) in Palette)
        {
            var b = new SolidColorBrush(C(dark ? d : l));
            b.Freeze();
            r[key] = b;
        }
        r["AccentColor"] = C(dark ? "#4F8CFF" : "#2B6BE6");
        if (initial) return;
        foreach (Window w in app.Windows) TitleBar(w);
        Changed?.Invoke();
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Dark or light title bar (Windows 10 2004 and later; ignored elsewhere).</summary>
    public static void TitleBar(Window w)
    {
        try
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            int dark = Pal.Dark ? 1 : 0;
            DwmSetWindowAttribute(h, 20, ref dark, sizeof(int));
        }
        catch { }
    }

    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>A brush for a colour used as text (see <see cref="Pal.Fg"/>).</summary>
    public static SolidColorBrush Fg(string hex)
    {
        var b = new SolidColorBrush(C(Pal.Fg(hex)));
        b.Freeze();
        return b;
    }
}
