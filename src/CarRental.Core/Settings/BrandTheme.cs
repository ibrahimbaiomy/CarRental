namespace CarRental.Core.Settings;

/// <summary>
/// The designed themes an Admin chooses from in Settings → Branding (D63, D71). Stored by name; the
/// migration <c>ThreeBrandThemes</c> moved the six earlier themes to the nearest of these.
/// </summary>
public enum BrandTheme
{
    /// <summary>The road: asphalt layers, concrete page, black controls with road-marking yellow.</summary>
    Asphalt,

    /// <summary>The ancient pigment: lapis sidebar with a gold active item, blue-grey page, Egyptian blue controls.</summary>
    EgyptianBlue,

    /// <summary>Desert and Red Sea: basalt-brown sidebar, warm off-white page, deep sea-teal controls, coral accent.</summary>
    Sinai,
}

/// <summary>
/// Every colour of one theme (D71), as <c>#RRGGBB</c>, plus its corner radii. The page renders them as daisyUI
/// theme variables. Layers, darkest to lightest in the staff area: sidebar band, sidebar body, then the page
/// (<see cref="Base200"/>), raised panels and borders (<see cref="Base300"/>) and cards and inputs
/// (<see cref="Base100"/>). Primary is for filled controls, the active item and focus, never for text on the
/// page (UI guidelines §1.1).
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
    string SidebarActiveContent,
    string Base100,
    string Base200,
    string Base300,
    string BaseContent,
    string Info,
    string Success,
    string Warning,
    string Error,
    string RadiusBox,
    string RadiusField,
    string RadiusSelector)
{
    /// <summary>Text on the filled status colours, the same in every theme.</summary>
    public const string StatusContent = "#FFFFFF";

    /// <summary>Muted text is <see cref="BaseContent"/> at this opacity (<c>text-base-content/70</c>).</summary>
    public const double MutedOpacity = 0.70;
}

public static class BrandThemes
{
    public const BrandTheme Default = BrandTheme.Asphalt;

    private static readonly IReadOnlyDictionary<BrandTheme, BrandPalette> Palettes = new Dictionary<BrandTheme, BrandPalette>
    {
        [BrandTheme.Asphalt] = new(
            Primary: "#1E2227", PrimaryContent: "#FFD23F",
            Secondary: "#4A525C", SecondaryContent: "#FFFFFF",
            Accent: "#6A1BB0", AccentContent: "#FFFFFF",
            Sidebar: "#313842", SidebarBand: "#0A0B0D", SidebarContent: "#EEF0F2", SidebarMuted: "#AEB6C0",
            SidebarActive: "#FFD23F", SidebarActiveContent: "#111316",
            Base100: "#FFFFFF", Base200: "#D9DCE0", Base300: "#BCC2C9", BaseContent: "#14171B",
            Info: "#1A3FA8", Success: "#11592B", Warning: "#8A3B07", Error: "#A11616",
            RadiusBox: "0.375rem", RadiusField: "0.25rem", RadiusSelector: "0.25rem"),
        [BrandTheme.EgyptianBlue] = new(
            Primary: "#1E3FAE", PrimaryContent: "#FFFFFF",
            Secondary: "#2D3557", SecondaryContent: "#FFFFFF",
            Accent: "#0A5A70", AccentContent: "#FFFFFF",
            Sidebar: "#22348A", SidebarBand: "#070E33", SidebarContent: "#EEF1FC", SidebarMuted: "#B9C3EC",
            SidebarActive: "#FFC930", SidebarActiveContent: "#0A1440",
            Base100: "#FFFFFF", Base200: "#E2E7F5", Base300: "#C3CCE6", BaseContent: "#111936",
            Info: "#1D4ED8", Success: "#12643A", Warning: "#934708", Error: "#B42318",
            RadiusBox: "0.75rem", RadiusField: "0.5rem", RadiusSelector: "0.5rem"),
        [BrandTheme.Sinai] = new(
            Primary: "#0B6E7A", PrimaryContent: "#FFFFFF",
            Secondary: "#5A4030", SecondaryContent: "#FFFFFF",
            Accent: "#931A4D", AccentContent: "#FFFFFF",
            Sidebar: "#4A3426", SidebarBand: "#1C110A", SidebarContent: "#F8EEE2", SidebarMuted: "#D8C2AA",
            SidebarActive: "#3FD0D2", SidebarActiveContent: "#0C2526",
            Base100: "#FFFDF9", Base200: "#F3EBDF", Base300: "#DCCAAE", BaseContent: "#2A1D14",
            Info: "#1A47A8", Success: "#1F5E1F", Warning: "#8A3E04", Error: "#9E1F18",
            RadiusBox: "1.25rem", RadiusField: "0.75rem", RadiusSelector: "1rem"),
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
