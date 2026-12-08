namespace PCAsistan.Core;

/// <summary>
/// Status colours as hex strings, for values that lists and tables bind to. On the light theme they are
/// darker so coloured text stays readable on white.
/// </summary>
public static class Pal
{
    /// <summary>Set by the theme; dark until the theme is applied.</summary>
    public static bool Dark = true;

    public static string Good => Dark ? "#3DD68C" : "#12895A";
    public static string Warn => Dark ? "#F5B83D" : "#A36A00";
    public static string Bad => Dark ? "#FF5D6C" : "#D02F3E";
    public static string Muted => Dark ? "#9AA0AE" : "#687080";
    public static string Accent => Dark ? "#4F8CFF" : "#2B6BE6";
    public static string Orange => Dark ? "#FF8A4C" : "#C4531A";
    public static string Pink => Dark ? "#FF6B8B" : "#CF3459";
    public static string Purple => Dark ? "#A78BFA" : "#7347D6";

    /// <summary>Any colour used as text: unchanged on the dark theme, the readable variant (or a darker shade) on the light one.</summary>
    public static string Fg(string hex)
    {
        if (Dark) return hex;
        switch (hex.ToUpperInvariant())
        {
            case "#3DD68C": return Good;
            case "#F5B83D": return Warn;
            case "#FF5D6C": case "#F25F5C": return Bad;
            case "#9AA0AE": return Muted;
            case "#4F8CFF": return Accent;
            case "#FF8A4C": return Orange;
            case "#FF6B8B": return Pink;
            case "#A78BFA": case "#B07CFF": case "#BA8CFF": return Purple;
        }
        try
        {
            var h = hex.TrimStart('#');
            if (h.Length == 8) h = h[2..];
            int r = Convert.ToInt32(h[..2], 16), g = Convert.ToInt32(h[2..4], 16), b = Convert.ToInt32(h[4..6], 16);
            return $"#{(int)(r * 0.7):X2}{(int)(g * 0.7):X2}{(int)(b * 0.7):X2}";
        }
        catch { return hex; }
    }
}
