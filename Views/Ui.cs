using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using PCAsistan.Core;

namespace PCAsistan.Views;

/// <summary>Small builders for pages written in code (cards, stat tiles, read-only grids) so they match the XAML pages.</summary>
public static class Ui
{
    private static object R(string key) => Application.Current.FindResource(key);
    public static Brush Br(string key) => (Brush)R(key);
    public static Style St(string key) => (Style)R(key);

    public static StackPanel Page(string title, string subtitle, out ScrollViewer scroll, UIElement? headerRight = null)
    {
        var root = new StackPanel { Margin = new Thickness(28, 24, 16, 16) };
        var head = new DockPanel();
        if (headerRight != null) { DockPanel.SetDock(headerRight, Dock.Right); head.Children.Add(headerRight); }
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = title, Style = St("PageTitle") });
        titles.Children.Add(new TextBlock { Text = subtitle, Style = St("PageSubtitle"), TextWrapping = TextWrapping.Wrap });
        head.Children.Add(titles);
        root.Children.Add(head);
        scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
        return root;
    }

    /// <summary>A card with an upper-case title, optional controls on the right of the title, and content.</summary>
    public static Border Card(string title, UIElement? content, UIElement? right = null, string? note = null)
    {
        var sp = new StackPanel();
        var head = new DockPanel();
        if (right != null) { DockPanel.SetDock(right, Dock.Right); head.Children.Add(right); }
        head.Children.Add(new TextBlock { Text = title, Style = St("CardTitle"), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(head);
        if (note != null) sp.Children.Add(new TextBlock { Text = note, Style = St("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) });
        if (content != null) sp.Children.Add(content);
        return new Border { Style = St("Card"), Child = sp };
    }

    public static StackPanel Row(params UIElement[] items)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) sp.Children.Add(i);
        return sp;
    }

    public static Button Btn(string text, RoutedEventHandler click, bool accent = false, double right = 8)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, right, 0) };
        if (accent) b.Style = St("AccentBtn");
        b.Click += click;
        return b;
    }

    /// <summary>Stat tile: small coloured title, big value, small note under it.</summary>
    public static Border Tile(string title, TextBlock value, TextBlock? note = null, string color = "#4F8CFF")
    {
        value.Style = St("BigValue");
        value.Margin = new Thickness(0, 6, 0, 0);
        if (value.Text.Length == 0) value.Text = "–";
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.Fg(color) });
        sp.Children.Add(value);
        if (note != null) { note.Style = St("Muted"); note.TextWrapping = TextWrapping.Wrap; note.Margin = new Thickness(0, 4, 0, 0); sp.Children.Add(note); }
        return new Border { Style = St("Card"), Child = sp };
    }

    /// <summary>Read-only DataGrid with (header, binding path, width) columns; width ≤ 0 means star.</summary>
    public static DataGrid Grid(double maxHeight, params (string header, string path, double width)[] cols)
    {
        var g = new DataGrid { MaxHeight = maxHeight, IsReadOnly = true, AutoGenerateColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column };
        foreach (var (h, p, w) in cols)
            g.Columns.Add(new DataGridTextColumn
            {
                Header = h, Binding = new Binding(p),
                Width = w <= 0 ? new DataGridLength(w == 0 ? 1 : -w, DataGridLengthUnitType.Star) : new DataGridLength(w)
            });
        return g;
    }

    public static TextBlock Muted(string text = "") => new() { Text = text, Style = St("Muted"), TextWrapping = TextWrapping.Wrap };

    // ---- Sentence case for card titles (written in capitals in the source and the translations) ----

    private static readonly HashSet<string> Acronyms = new(StringComparer.Ordinal)
    {
        "USB", "PC", "CPU", "GPU", "RAM", "SSD", "HDD", "DNS", "IP", "VPN", "BIOS", "UEFI", "NTFS", "FAT32", "AI", "KB", "HDMI",
        "SMART", "TPM", "LAN", "MAC", "ID", "URL", "DPI", "FPS", "HTTP", "HTTPS", "DHCP", "MTU", "OEM", "UAC", "WSL", "SMB", "RDP",
        "SSID", "MB", "GB", "TB", "JSON", "API", "VHD", "VHDX", "ISO", "ARP", "TCP", "UDP", "PID", "OS", "HID", "DLL", "EXE", "MSI",
        "NAS", "NAT", "SSH", "CSV", "PDF", "LTS", "UPS", "AC", "DC", "RGB", "LED", "NVIDIA", "AMD", "OK", "VRAM", "IPV4", "IPV6",
        "S.M.A.R.T", "QR", "TV", "BT", "PIN", "DVD", "CD", "SD", "XML", "HTML", "SHA"
    };

    private static readonly Dictionary<string, string> Proper = new(StringComparer.Ordinal)
    {
        ["WINDOWS"] = "Windows", ["BLUETOOTH"] = "Bluetooth", ["MICROSOFT"] = "Microsoft", ["DEFENDER"] = "Defender", ["STORE"] = "Store",
        ["DOCKER"] = "Docker", ["ONEDRIVE"] = "OneDrive", ["OFFICE"] = "Office", ["EXPLORER"] = "Explorer", ["CHROME"] = "Chrome",
        ["EDGE"] = "Edge", ["FIREFOX"] = "Firefox", ["STEAM"] = "Steam", ["APPDATA"] = "AppData", ["GITHUB"] = "GitHub",
        ["WINGET"] = "winget", ["POWERSHELL"] = "PowerShell", ["ASİSTAN"] = "Asistan", ["ASISTAN"] = "Asistan", ["WI-FI"] = "Wi-Fi",
        ["WIFI"] = "Wi-Fi", ["IPV4"] = "IPv4", ["IPV6"] = "IPv6", ["NVME"] = "NVMe", ["GHZ"] = "GHz", ["MHZ"] = "MHz",
        ["EXFAT"] = "exFAT", ["OLLAMA"] = "Ollama", ["LINUX"] = "Linux", ["GOOGLE"] = "Google", ["DROPBOX"] = "Dropbox",
        ["NODE"] = "Node", ["PYTHON"] = "Python", ["JAVA"] = "Java", ["VISUAL"] = "Visual", ["STUDIO"] = "Studio", ["XBOX"] = "Xbox",
        ["UPDATE"] = "Update", ["HYPER-V"] = "Hyper-V", ["SPOTIFY"] = "Spotify", ["DISCORD"] = "Discord", ["NET"] = "NET"
    };

    private static readonly Regex Word = new(@"[\p{L}\p{N}]+(?:[-.][\p{L}\p{N}]+)*", RegexOptions.Compiled);

    /// <summary>"EŞLEŞMİŞ CİHAZLAR" → "Eşleşmiş cihazlar", keeping acronyms (USB) and names (Windows). Text with lower-case letters is left alone.</summary>
    public static string Sentence(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return s;
        var c = Loc.Culture;
        if (s != s.ToUpper(c) || !s.Any(char.IsLetter)) return s;
        // Each "·"-separated part (e.g. "DİL · LANGUAGE") starts with a capital
        return string.Join(" · ", s.Split(" · ").Select(part =>
        {
            var low = Word.Replace(part, m =>
            {
                var w = m.Value;
                if (Acronyms.Contains(w) || w.Any(char.IsDigit) && w.Length <= 5) return w;
                if (Proper.TryGetValue(w, out var p)) return p;
                // "UPDATE" alone is only a name after "Windows"; elsewhere lower case is right
                return w.ToLower(c);
            });
            low = low.Replace("Update", "update");
            low = low.Replace("Windows update", "Windows Update");
            int i = 0;
            while (i < low.Length && !char.IsLetter(low[i])) i++;
            return i < low.Length ? low[..i] + low[i].ToString().ToUpper(c) + low[(i + 1)..] : low;
        }));
    }

    /// <summary>Shows a card title in sentence case (translating it first if the language walk hasn't reached it yet).</summary>
    public static void SentenceTitle(TextBlock tb)
    {
        if (BindingOperations.IsDataBound(tb, TextBlock.TextProperty) || tb.Inlines.Count > 1) return;
        var t = tb.Text;
        if (Loc.Find(t) is string tr) t = tr;
        var s = Sentence(t);
        if (s != tb.Text) tb.Text = s;
    }
}
