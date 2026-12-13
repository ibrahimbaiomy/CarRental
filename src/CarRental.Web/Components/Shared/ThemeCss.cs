using System.Text;
using CarRental.Core.Settings;

namespace CarRental.Web.Components.Shared;

/// <summary>
/// The CSS variables of a <see cref="BrandTheme"/> (D63, D64): daisyUI's colour and radius variables plus the sidebar layers.
/// App.razor puts them on <c>:root</c>; the theme preview in Settings puts them on one element. The values
/// come only from the fixed catalog in Core, never from user input.
/// </summary>
public static class ThemeCss
{
    public static string Declarations(BrandTheme theme)
    {
        var p = BrandThemes.Get(theme);
        var vars = new (string Name, string Value)[]
        {
            ("--color-base-100", p.Base100),
            ("--color-base-200", p.Base200),
            ("--color-base-300", p.Base300),
            ("--color-base-content", p.BaseContent),
            ("--color-primary", p.Primary),
            ("--color-primary-content", p.PrimaryContent),
            ("--color-secondary", p.Secondary),
            ("--color-secondary-content", p.SecondaryContent),
            ("--color-accent", p.Accent),
            ("--color-accent-content", p.AccentContent),
            ("--color-neutral", p.Sidebar),
            ("--color-neutral-content", p.SidebarContent),
            ("--color-info", p.Info),
            ("--color-info-content", BrandPalette.StatusContent),
            ("--color-success", p.Success),
            ("--color-success-content", BrandPalette.StatusContent),
            ("--color-warning", p.Warning),
            ("--color-warning-content", BrandPalette.StatusContent),
            ("--color-error", p.Error),
            ("--color-error-content", BrandPalette.StatusContent),
            ("--color-sidebar", p.Sidebar),
            ("--color-sidebar-band", p.SidebarBand),
            ("--color-sidebar-content", p.SidebarContent),
            ("--color-sidebar-muted", p.SidebarMuted),
            ("--color-sidebar-active", p.SidebarActive),
            ("--color-sidebar-active-content", p.SidebarActiveContent),
            ("--radius-box", p.RadiusBox),
            ("--radius-field", p.RadiusField),
            ("--radius-selector", p.RadiusSelector),
        };

        var css = new StringBuilder();
        foreach (var (name, value) in vars)
        {
            css.Append(name).Append(':').Append(value).Append(';');
        }

        return css.ToString();
    }

    /// <summary>The whole <c>:root</c> rule for the page head.</summary>
    public static string RootRule(BrandTheme theme) => $":root{{{Declarations(theme)}}}";
}
