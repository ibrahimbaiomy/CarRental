namespace CarRental.Core.Settings;

/// <summary>The designed colour themes an Admin chooses from in Settings → Branding (D63). Stored by name.</summary>
public enum BrandTheme
{
    Teal,
    Navy,
    RoyalBlue,
    Emerald,
    Burgundy,
    CharcoalAmber,
}

/// <summary>
/// Colours of one theme (D63), as <c>#RRGGBB</c>. The page renders them as daisyUI theme variables; the
/// base and status colours are the same in every theme. Primary is for filled controls, the active item and
/// focus, never for text on the page (UI guidelines §1.1). The sidebar has its own layers: band (logo strip),
/// body, muted section titles and the active item.
/// </summary>
public sealed record BrandPalette(
    string Primary,
    string PrimaryContent,
    string Secondary,
    string SecondaryContent,
    string Accent,
    string AccentContent,
    string Sidebar,
    string SidebarBand,
    string SidebarContent,
    string SidebarMuted,
    string SidebarActive,
    string SidebarActiveContent);

/// <summary>Colours shared by every theme: surfaces, text and statuses (UI guidelines §1.1, §2).</summary>
public static class BrandBaseColors
{
    public const string Base100 = "#FFFFFF";
    public const string Base200 = "#F4F6F8";
    public const string Base300 = "#E3E7EC";
    public const string BaseContent = "#1B2430";

    /// <summary>Muted text is <see cref="BaseContent"/> at this opacity (<c>text-base-content/70</c>).</summary>
    public const double MutedOpacity = 0.70;

    public const string Info = "#1D4ED8";
    public const string Success = "#166534";
    public const string Warning = "#A04A0C";
    public const string Error = "#B91C1C";

    /// <summary>Text on the filled status colours.</summary>
    public const string StatusContent = "#FFFFFF";
}

public static class BrandThemes
{
    public const BrandTheme Default = BrandTheme.Teal;

    private static readonly IReadOnlyDictionary<BrandTheme, BrandPalette> Palettes = new Dictionary<BrandTheme, BrandPalette>
    {
        [BrandTheme.Teal] = new(
            Primary: "#0F766E", PrimaryContent: "#FFFFFF",
            Secondary: "#334155", SecondaryContent: "#FFFFFF",
            Accent: "#6D28D9", AccentContent: "#FFFFFF",
            Sidebar: "#0F2A2C", SidebarBand: "#0A1E20", SidebarContent: "#E2EFEE", SidebarMuted: "#8FB3B0",
            SidebarActive: "#2DD4BF", SidebarActiveContent: "#042F2E"),
        [BrandTheme.Navy] = new(
            Primary: "#1E40AF", PrimaryContent: "#FFFFFF",
            Secondary: "#475569", SecondaryContent: "#FFFFFF",
            Accent: "#A21CAF", AccentContent: "#FFFFFF",
            Sidebar: "#0F1A36", SidebarBand: "#0A1228", SidebarContent: "#E2E8F4", SidebarMuted: "#94A3C4",
            SidebarActive: "#60A5FA", SidebarActiveContent: "#0B1B3A"),
        [BrandTheme.RoyalBlue] = new(
            Primary: "#2563EB", PrimaryContent: "#FFFFFF",
            Secondary: "#334155", SecondaryContent: "#FFFFFF",
            Accent: "#BE185D", AccentContent: "#FFFFFF",
            Sidebar: "#111C44", SidebarBand: "#0B1433", SidebarContent: "#E3E8F8", SidebarMuted: "#9AA6CF",
            SidebarActive: "#93C5FD", SidebarActiveContent: "#0B1433"),
        [BrandTheme.Emerald] = new(
            Primary: "#047857", PrimaryContent: "#FFFFFF",
            Secondary: "#374151", SecondaryContent: "#FFFFFF",
            Accent: "#6D28D9", AccentContent: "#FFFFFF",
            Sidebar: "#0B2A22", SidebarBand: "#071E18", SidebarContent: "#DFF1EA", SidebarMuted: "#8DB8A9",
            SidebarActive: "#34D399", SidebarActiveContent: "#052E22"),
        [BrandTheme.Burgundy] = new(
            Primary: "#9F1239", PrimaryContent: "#FFFFFF",
            Secondary: "#44403C", SecondaryContent: "#FFFFFF",
            Accent: "#4338CA", AccentContent: "#FFFFFF",
            Sidebar: "#2B0D17", SidebarBand: "#1F0810", SidebarContent: "#F5E6EA", SidebarMuted: "#C29AA6",
            SidebarActive: "#FB7185", SidebarActiveContent: "#3B0714"),
        [BrandTheme.CharcoalAmber] = new(
            Primary: "#C97208", PrimaryContent: "#1C1917",
            Secondary: "#3F3F46", SecondaryContent: "#FFFFFF",
            Accent: "#6D28D9", AccentContent: "#FFFFFF",
            Sidebar: "#1F2328", SidebarBand: "#16191D", SidebarContent: "#E7E5E4", SidebarMuted: "#A8A29E",
            SidebarActive: "#F59E0B", SidebarActiveContent: "#1C1917"),
    };

    public static IReadOnlyList<BrandTheme> All { get; } = Enum.GetValues<BrandTheme>();

    /// <summary>The palette of a theme; an unknown value falls back to the default theme.</summary>
    public static BrandPalette Get(BrandTheme theme) =>
        Palettes.TryGetValue(theme, out var palette) ? palette : Palettes[Default];
}

/// <summary>WCAG 2 contrast for <c>#RRGGBB</c> colours (D63).</summary>
public static class ColorContrast
{
    /// <summary>Contrast ratio between two opaque colours, 1 to 21.</summary>
    public static double Ratio(string a, string b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary><paramref name="color"/> laid over <paramref name="background"/> at <paramref name="amount"/> (0–1), in sRGB.</summary>
    public static string Mix(string color, double amount, string background)
    {
        var (r1, g1, b1) = Parse(color);
        var (r2, g2, b2) = Parse(background);
        int Channel(int c, int bg) => (int)Math.Round(c * amount + bg * (1 - amount));
        return $"#{Channel(r1, r2):X2}{Channel(g1, g2):X2}{Channel(b1, b2):X2}";
    }

    public static bool IsHex(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    private static double Luminance(string hex)
    {
        var (r, g, b) = Parse(hex);
        static double Linear(int c)
        {
            var s = c / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
    }

    private static (int R, int G, int B) Parse(string hex)
    {
        if (!IsHex(hex))
        {
            throw new FormatException($"'{hex}' is not a #RRGGBB colour.");
        }

        return (Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));
    }
}
