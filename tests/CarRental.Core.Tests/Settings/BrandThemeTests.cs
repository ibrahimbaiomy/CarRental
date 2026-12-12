using CarRental.Core.Settings;

namespace CarRental.Core.Tests.Settings;

/// <summary>
/// D63, D71: every designed theme meets WCAG contrast (4.5:1 for text, 3:1 for controls) on each of its own
/// layers, and the layers are far enough apart to be seen.
/// </summary>
public class BrandThemeTests
{
    private const double Text = 4.5;
    private const double Control = 3.0;

    // daisyUI soft badges and alerts tint the colour at 8% over the surface; 10% here leaves a margin.
    private const double SoftTint = 0.10;

    // Neighbouring layers must differ by at least this luminance contrast, so a card stands off the page and
    // the sidebar band off the sidebar body (D71: no near-identical shades).
    private const double CardOnPage = 1.15;
    private const double RaisedOnPage = 1.2;
    private const double SidebarBandOnBody = 1.5;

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
        AssertContrast(p.SidebarContent, p.Sidebar, Text, "sidebar item text");
        AssertContrast(p.SidebarContent, p.SidebarBand, Text, "sidebar band text");
        AssertContrast(p.SidebarMuted, p.Sidebar, Text, "sidebar section title");
        AssertContrast(p.SidebarActiveContent, p.SidebarActive, Text, "active sidebar item text");
        // Home hero: sidebar (neutral) background with a primary glow of at most 30% (UI guidelines §10).
        AssertContrast(p.SidebarContent, ColorContrast.Mix(p.Primary, 0.30, p.Sidebar), Text, "hero text on the primary glow");

        foreach (var (surface, background) in Surfaces(p))
        {
            AssertContrast(p.BaseContent, background, Text, $"text on {surface}");
            AssertContrast(Muted(p, background), background, Text, $"muted text on {surface}");
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Status_and_accent_badges_are_readable_on_cards_and_on_the_page(BrandTheme theme)
    {
        var p = BrandThemes.Get(theme);
        var tones = new[] { ("info", p.Info), ("success", p.Success), ("warning", p.Warning), ("error", p.Error) };

        foreach (var (name, color) in tones)
        {
            AssertContrast(BrandPalette.StatusContent, color, Text, $"{name} fill text");
        }

        foreach (var (name, color) in tones.Append(("accent", p.Accent)))
        {
            AssertContrast(color, ColorContrast.Mix(color, SoftTint, p.Base100), Text, $"{name} soft badge on a card");
            AssertContrast(color, ColorContrast.Mix(color, SoftTint, p.Base200), Text, $"{name} soft badge on the page");
        }
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Controls_have_at_least_3_to_1_against_their_background(BrandTheme theme)
    {
        var p = BrandThemes.Get(theme);

        AssertContrast(p.Primary, p.Base100, Control, "primary control on cards");
        AssertContrast(p.Primary, p.Base200, Control, "primary control on the page");
        AssertContrast(p.Secondary, p.Base100, Control, "secondary control on cards");
        AssertContrast(p.Accent, p.Base100, Control, "accent on cards");
        AssertContrast(p.SidebarActive, p.Sidebar, Control, "active sidebar item");
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Layers_are_clearly_distinguishable(BrandTheme theme)
    {
        var p = BrandThemes.Get(theme);

        AssertContrast(p.Base100, p.Base200, CardOnPage, "card on the page");
        AssertContrast(p.Base300, p.Base200, RaisedOnPage, "raised panel or border on the page");
        AssertContrast(p.SidebarBand, p.Sidebar, SidebarBandOnBody, "sidebar band on the sidebar body");
        AssertContrast(p.SidebarActive, p.Sidebar, Text, "active sidebar item on the sidebar body");
        AssertContrast(p.Sidebar, p.Base200, Text, "sidebar against the page");
    }

    [Fact]
    public void Every_theme_has_a_palette_of_valid_colours_and_radii()
    {
        Assert.Equal(3, BrandThemes.All.Count);
        foreach (var theme in BrandThemes.All)
        {
            var p = BrandThemes.Get(theme);
            var props = typeof(BrandPalette).GetProperties().Where(x => x.PropertyType == typeof(string)).ToList();
            foreach (var prop in props)
            {
                var value = (string)prop.GetValue(p)!;
                if (prop.Name.StartsWith("Radius", StringComparison.Ordinal))
                {
                    Assert.Matches(@"^\d+(\.\d+)?rem$", value);
                }
                else
                {
                    Assert.True(ColorContrast.IsHex(value), $"{theme}.{prop.Name}: '{value}'");
                }
            }
        }
    }

    [Fact]
    public void Unknown_theme_falls_back_to_the_default()
    {
        Assert.Equal(BrandThemes.Get(BrandThemes.Default), BrandThemes.Get((BrandTheme)99));
    }

    [Theory]
    [InlineData("#FFFFFF", "#000000", 21.0)]
    [InlineData("#777777", "#FFFFFF", 4.48)]
    [InlineData("#0F766E", "#0F766E", 1.0)]
    public void Ratio_follows_wcag(string a, string b, double expected)
    {
        Assert.Equal(expected, ColorContrast.Ratio(a, b), 2);
    }

    private static IEnumerable<(string Name, string Color)> Surfaces(BrandPalette p) =>
        [("cards", p.Base100), ("the page", p.Base200), ("raised panels", p.Base300)];

    // Muted text is drawn at an opacity, so it is checked as mixed over the surface it sits on.
    private static string Muted(BrandPalette p, string background) =>
        ColorContrast.Mix(p.BaseContent, BrandPalette.MutedOpacity, background);

    private static void AssertContrast(string foreground, string background, double minimum, string what)
    {
        var ratio = ColorContrast.Ratio(foreground, background);
        Assert.True(ratio >= minimum, $"{what}: {foreground} on {background} is {ratio:0.00}:1, needs {minimum}:1");
    }
}
