using CarRental.Core.Notifications;

namespace CarRental.Core.Tests.Notifications;

/// <summary>Plain-text templates in the fixed layout; nothing user-entered can add HTML or links (D57).</summary>
public class EmailRendererTests
{
    private static readonly EmailBrandingDto Branding = new("Nile Cars", "https://cars.test/media/logo.webp", "0100", "info@cars.test", "Cairo");

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<a href=\"https://evil.test\">click</a>")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("\"><b>bold</b>")]
    public void Every_placeholder_value_is_html_encoded(string hostile)
    {
        var values = new Dictionary<string, string> { ["FullName"] = hostile, ["Car"] = hostile, ["Bookings"] = hostile };

        var html = EmailRenderer.RenderEmail("Hello {{FullName}}\nCar: {{Car}} {{Bookings}}", values, Branding, "en", "Open");

        Assert.DoesNotContain(hostile, html);
        Assert.DoesNotContain("evil.test\"", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img src=x", html);
        Assert.DoesNotContain("<b>bold", html);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(hostile), html);
    }

    [Fact]
    public void Html_typed_into_the_template_is_shown_as_text()
    {
        var html = EmailRenderer.RenderBody("<b>Hi</b> <a href=\"https://x.test\">x</a>", new Dictionary<string, string>(), "Open");

        Assert.Equal("<p style=\"margin:0 0 14px 0;\">&lt;b&gt;Hi&lt;/b&gt; &lt;a href=&quot;https://x.test&quot;&gt;x&lt;/a&gt;</p>", html);
    }

    [Fact]
    public void Each_non_empty_line_becomes_a_paragraph()
    {
        var html = EmailRenderer.RenderBody("First\r\n\r\n  Second  \nThird", new Dictionary<string, string>(), "Open");

        Assert.Equal(3, html.Split("<p ").Length - 1);
        Assert.Contains(">First</p>", html);
        Assert.Contains(">Second</p>", html);
        Assert.Contains(">Third</p>", html);
    }

    [Fact]
    public void A_value_with_line_breaks_keeps_them_encoded()
    {
        var html = EmailRenderer.RenderBody("Note: {{FullName}}", new Dictionary<string, string> { ["FullName"] = "a<b\nc" }, "Open");

        Assert.Contains("Note: a&lt;b<br>c", html);
    }

    [Fact]
    public void Link_becomes_a_button_with_the_label_and_an_encoded_href()
    {
        var values = new Dictionary<string, string> { ["Link"] = "https://cars.test/Account/ConfirmEmail?userId=1&code=a\"b" };

        var html = EmailRenderer.RenderBody("{{Link}}", values, "Confirm <email>");

        Assert.Contains("<a href=\"https://cars.test/Account/ConfirmEmail?userId=1&amp;code=a&quot;b\"", html);
        Assert.Contains(">Confirm &lt;email&gt;</a>", html);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<b>x</b>")]
    [InlineData("/relative/path")]
    [InlineData("not a url")]
    public void Only_an_absolute_http_link_becomes_a_button(string link)
    {
        var html = EmailRenderer.RenderBody("{{Link}}", new Dictionary<string, string> { ["Link"] = link }, "Open");

        Assert.DoesNotContain("<a ", html);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(link), html);
    }

    [Fact]
    public void Unknown_placeholders_stay_as_written()
    {
        Assert.Contains("{{Nope}}", EmailRenderer.RenderBody("x {{Nope}}", new Dictionary<string, string>(), "Open"));
        Assert.Equal("x {{Nope}}", EmailRenderer.RenderSubject("x {{Nope}}", new Dictionary<string, string>()));
    }

    [Theory]
    [InlineData("ar", "dir=\"rtl\"", "lang=\"ar\"")]
    [InlineData("en", "dir=\"ltr\"", "lang=\"en\"")]
    public void Layout_has_the_direction_of_the_language_and_the_branding(string language, string dir, string lang)
    {
        var html = EmailRenderer.RenderEmail("Body", new Dictionary<string, string>(), Branding, language, "Open");

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains(dir, html);
        Assert.Contains(lang, html);
        Assert.Contains("<img src=\"https://cars.test/media/logo.webp\"", html);
        Assert.Contains("Nile Cars", html);
        Assert.Contains("0100 · info@cars.test · Cairo", html);
    }

    [Fact]
    public void Branding_text_is_encoded_and_a_non_http_logo_is_left_out()
    {
        var branding = new EmailBrandingDto("<i>Co</i>", "javascript:x", "<b>1</b>", null, null);

        var html = EmailRenderer.RenderEmail("Body", new Dictionary<string, string>(), branding, "en", "Open");

        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<i>Co", html);
        Assert.Contains("&lt;i&gt;Co&lt;/i&gt;", html);
        Assert.Contains("&lt;b&gt;1&lt;/b&gt;", html);
    }

    [Fact]
    public void Subject_is_plain_text_on_one_line()
    {
        var subject = EmailRenderer.RenderSubject("Booking {{Number}} for {{FullName}}",
            new Dictionary<string, string> { ["Number"] = "BK-1", ["FullName"] = "Ali\r\nBcc: x@evil.test" });

        Assert.Equal("Booking BK-1 for Ali Bcc: x@evil.test", subject);
    }
}
