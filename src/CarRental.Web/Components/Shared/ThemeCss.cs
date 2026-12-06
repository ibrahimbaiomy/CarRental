using System.Text;
using CarRental.Core.Settings;

namespace CarRental.Web.Components.Shared;

/// <summary>
/// The CSS variables of a <see cref="BrandTheme"/> (D63): daisyUI's colour variables plus the sidebar layers.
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
            ("--color-base-100", BrandBaseColors.Base100),
            ("--color-base-200", BrandBaseColors.Base200),
            ("--color-base-300", BrandBaseColors.Base300),
            ("--color-base-content", BrandBaseColors.BaseContent),
            ("--color-primary", p.Primary),
            ("--color-primary-content", p.PrimaryContent),
            ("--color-secondary", p.Secondary),
            ("--color-secondary-content", p.SecondaryContent),
            ("--color-accent", p.Accent),
            ("--color-accent-content", p.AccentContent),
            ("--color-neutral", p.Sidebar),
            ("--color-neutral-content", p.SidebarContent),
            ("--color-info", BrandBaseColors.Info),
            ("--color-info-content", BrandBaseColors.StatusContent),
            ("--color-success", BrandBaseColors.Success),
            ("--color-success-content", BrandBaseColors.StatusContent),
            ("--color-warning", BrandBaseColors.Warning),
            ("--color-warning-content", BrandBaseColors.StatusContent),
            ("--color-error", BrandBaseColors.Error),
            ("--color-error-content", BrandBaseColors.StatusContent),
            ("--color-sidebar", p.Sidebar),
            ("--color-sidebar-band", p.SidebarBand),
            ("--color-sidebar-content", p.SidebarContent),
            ("--color-sidebar-muted", p.SidebarMuted),
            ("--color-sidebar-active", p.SidebarActive),
            ("--color-sidebar-active-content", p.SidebarActiveContent),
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
