using System.Text.RegularExpressions;
using CarRental.Web.Components.Shared;
using CarRental.Web.Tests.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CarRental.Web.Tests.Ui;

/// <summary>
/// UI guidelines §6: a popup taller than the screen scrolls its body and keeps its Save and Cancel buttons in view,
/// whether they sit in the Footer slot or in PopupActions inside the form. Renders the real components with the
/// app's services, and checks that every class the layout depends on exists in the built stylesheet.
/// </summary>
public partial class PopupTests : IClassFixture<CarRentalWebFactory>
{
    private readonly CarRentalWebFactory _app;

    public PopupTests(CarRentalWebFactory app)
    {
        _app = app;
    }

    [Fact]
    public async Task A_long_editor_popup_keeps_save_and_cancel_in_a_sticky_row_of_the_scrolling_body()
    {
        var html = await RenderPopupAsync(LongContent(withActions: true), footer: null);

        var box = Single(ModalBox(), html);
        Assert.Contains("max-h-[calc(100dvh-1rem)]", box);    // never taller than the screen
        Assert.Contains("overflow-hidden", box);

        var body = Single(Body(), html);
        Assert.Contains("min-h-0", body);                      // may shrink below its content ...
        Assert.Contains("overflow-y-auto", body);              // ... and scrolls instead

        var actions = Single(Actions(), html);
        Assert.Contains("sticky", actions);
        Assert.Contains("bottom-0", actions);
        Assert.Matches("<div class=\"popup-actions[^\"]*\">\\s*<button type=\"button\"[^>]*>Cancel</button><button type=\"submit\"[^>]*>Save</button>", html);
    }

    [Fact]
    public async Task A_long_popup_with_a_footer_keeps_its_buttons_outside_the_scrolling_body()
    {
        RenderFragment footer = b => b.AddMarkupContent(0, "<button type=\"button\">Cancel</button><button type=\"button\">Save</button>");
        var html = await RenderPopupAsync(LongContent(withActions: false), footer);

        // The footer follows the scrolling body as its sibling (not inside it) and does not shrink.
        Assert.Matches(@"class=""[^""]*overflow-y-auto[^""]*"">[\s\S]*</form>\s*</div>\s*<footer class=""[^""]*shrink-0", html);
        var footerHtml = html[html.IndexOf("<footer", StringComparison.Ordinal)..];
        Assert.Contains(">Cancel</button>", footerHtml);
        Assert.Contains(">Save</button>", footerHtml);
        Assert.DoesNotContain("popup-actions", html);
    }

    [Fact]
    public async Task The_stylesheet_has_every_class_the_popup_layout_depends_on()
    {
        var css = await _app.CreateBrowser().GetStringAsync("css/app.css");

        foreach (var selector in new[]
        {
            ".modal-box", ".modal-open", ".modal-bottom", ".modal-backdrop", @".max-h-\[calc\(100dvh-1rem\)\]",
            ".overflow-hidden", ".overflow-y-auto", ".min-h-0", ".flex-1", ".shrink-0", ".sticky", ".bottom-0",
            ".btn-primary", ".btn-ghost",
        })
        {
            Assert.True(css.Contains(selector, StringComparison.Ordinal), $"{selector} is missing from css/app.css");
        }
    }

    private async Task<string> RenderPopupAsync(RenderFragment content, RenderFragment? footer)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        await using var renderer = new HtmlRenderer(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = new Dictionary<string, object?>
            {
                [nameof(Popup.IsOpen)] = true,
                [nameof(Popup.Title)] = "Long form",
                [nameof(Popup.Size)] = PopupSize.Large,
                [nameof(Popup.ChildContent)] = content,
            };
            if (footer is not null)
            {
                parameters[nameof(Popup.Footer)] = footer;
            }

            var output = await renderer.RenderComponentAsync<Popup>(ParameterView.FromDictionary(parameters));
            return output.ToHtmlString().Replace("\r\n", "\n", StringComparison.Ordinal);
        });
    }

    /// <summary>Far more than a screen of fields, then (optionally) the editor's own action row.</summary>
    private static RenderFragment LongContent(bool withActions) => b =>
    {
        b.OpenElement(0, "form");
        b.AddAttribute(1, "action", "save"); // explicit action: the static renderer has no page address to fill in
        for (var i = 0; i < 120; i++)
        {
            b.AddMarkupContent(1, $"<p><label>Field {i}</label><input class=\"input w-full\" /></p>");
        }

        if (withActions)
        {
            b.OpenComponent<PopupActions>(2);
            b.AddAttribute(3, nameof(PopupActions.ChildContent), (RenderFragment)(a =>
                a.AddMarkupContent(0, "<button type=\"button\" class=\"btn btn-ghost\">Cancel</button><button type=\"submit\" class=\"btn btn-primary\">Save</button>")));
            b.CloseComponent();
        }

        b.CloseElement();
    };

    private static string Single(Regex regex, string html)
    {
        var matches = regex.Matches(html);
        Assert.Single(matches);
        return matches[0].Groups[1].Value;
    }

    [GeneratedRegex("<div class=\"(modal-box[^\"]*)\"")]
    private static partial Regex ModalBox();

    [GeneratedRegex("</header>\\s*<div class=\"([^\"]*)\"")]
    private static partial Regex Body();

    [GeneratedRegex("<div class=\"(popup-actions[^\"]*)\"")]
    private static partial Regex Actions();
}
