using CarRental.Core.Settings;
using static CarRental.Core.Settings.BrandBaseColors;

namespace CarRental.Core.Tests.Settings;

/// <summary>D63: every designed theme meets WCAG contrast, 4.5:1 for text and 3:1 for controls.</summary>
public class BrandThemeTests
{
    private const double Text = 4.5;
    private const double Control = 3.0;

    // daisyUI soft badges and alerts tint the colour at 8% over base-100; 10% here leaves a margin.
    private const double SoftTint = 0.10;

    public static TheoryData<BrandTheme> Themes()
    {
        var data = new TheoryData<BrandTheme>();
        foreach (var theme in BrandThemes.All)
        {
            data.Add(theme);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Text_on_every_layer_has_at_least_4_5_to_1(BrandTheme theme)
    {
        var p = BrandThemes.Get(theme);

        AssertContrast(p.PrimaryContent, p.Primary, Text, "primary button text");
        AssertContrast(p.SecondaryContent, p.Secondary, Text, "secondary button text");
        AssertContrast(p.AccentContent, p.Accent, Text, "accent fill text");
        AssertContrast(p.Accent, Tint(p.Accent), Text, "accent soft badge text");
        AssertContrast(p.SidebarContent, p.Sidebar, Text, "sidebar item text");
        AssertContrast(p.SidebarContent, p.SidebarBand, Text, "sidebar band text");
        AssertContrast(p.SidebarMuted, p.Sidebar, Text, "sidebar section title");
        AssertContrast(p.SidebarActiveContent, p.SidebarActive, Text, "active sidebar item text");
        // Home hero: sidebar (neutral) background with a primary glow of at most 30% (UI guidelines §10).
        AssertContrast(p.SidebarContent, ColorContrast.Mix(p.Primary, 0.30, p.Sidebar), Text, "hero text on the primary glow");
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Controls_have_at_least_3_to_1_against_their_background(BrandTheme theme)
    {
        var p = BrandThemes.Get(theme);

        AssertContrast(p.Primary, Base100, Control, "primary control on cards");
        AssertContrast(p.Primary, Base200, Control, "primary control on the page");
        AssertContrast(p.Secondary, Base100, Control, "secondary control on cards");
        AssertContrast(p.Accent, Base100, Control, "accent on cards");
        AssertContrast(p.SidebarActive, p.Sidebar, Control, "active sidebar item");
    }

    [Fact]
    public void Shared_surfaces_and_statuses_meet_the_text_contrast()
    {
        var muted = ColorContrast.Mix(BaseContent, MutedOpacity, Base200);
        AssertContrast(BaseContent, Base100, Text, "text on cards");
        AssertContrast(BaseContent, Base200, Text, "text on the page");
        AssertContrast(muted, Base200, Text, "muted text on the page");
        AssertContrast(ColorContrast.Mix(BaseContent, MutedOpacity, Base100), Base100, Text, "muted text on cards");

        foreach (var (name, color) in new[] { ("info", Info), ("success", Success), ("warning", Warning), ("error", Error) })
        {
            AssertContrast(StatusContent, color, Text, $"{name} fill text");
            AssertContrast(color, Tint(color), Text, $"{name} soft badge text");
        }
    }

    [Fact]
    public void Every_theme_has_a_palette_of_valid_colours()
    {
        Assert.Equal(6, BrandThemes.All.Count);
        foreach (var theme in BrandThemes.All)
        {
            var p = BrandThemes.Get(theme);
            var colours = typeof(BrandPalette).GetProperties().Select(x => (string)x.GetValue(p)!).ToList();
            Assert.All(colours, c => Assert.True(ColorContrast.IsHex(c), $"{theme}: '{c}'"));
        }
    }

    [Fact]
    public void Unknown_theme_falls_back_to_the_default()
    {
        Assert.Equal(BrandThemes.Get(BrandTheme.Teal), BrandThemes.Get((BrandTheme)99));
    }

    [Theory]
    [InlineData("#FFFFFF", "#000000", 21.0)]
    [InlineData("#777777", "#FFFFFF", 4.48)]
    [InlineData("#0F766E", "#0F766E", 1.0)]
    public void Ratio_follows_wcag(string a, string b, double expected)
    {
        Assert.Equal(expected, ColorContrast.Ratio(a, b), 2);
    }

    private static string Tint(string color) => ColorContrast.Mix(color, SoftTint, Base100);

    private static void AssertContrast(string foreground, string background, double minimum, string what)
    {
        var ratio = ColorContrast.Ratio(foreground, background);
        Assert.True(ratio >= minimum, $"{what}: {foreground} on {background} is {ratio:0.00}:1, needs {minimum}:1");
    }
}
