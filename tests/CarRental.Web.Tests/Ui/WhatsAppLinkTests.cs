using CarRental.Web.Infrastructure.Bookings;

namespace CarRental.Web.Tests.Ui;

public class WhatsAppLinkTests
{
    [Theory]
    [InlineData("01001234567", "201001234567")]
    [InlineData("+20 100 123 4567", "201001234567")]
    [InlineData("0020-100-123-4567", "201001234567")]
    [InlineData("+971 50 123 4567", "971501234567")]
    [InlineData("", null)]
    [InlineData("call us", null)]
    [InlineData("123", null)]
    public void Number_is_international_digits_only(string phone, string? expected) =>
        Assert.Equal(expected, WhatsAppLink.Number(phone));

    [Fact]
    public void The_message_is_encoded()
    {
        Assert.Equal("https://wa.me/201001234567?text=Toyota%20Corolla%20%26%20more", WhatsAppLink.For("01001234567", "Toyota Corolla & more"));
        Assert.Null(WhatsAppLink.For(null, "x"));
    }
}

public class GalleryRulesTests
{
    [Theory]
    [InlineData(0, 5, 1, 1)]
    [InlineData(4, 5, 1, 0)]
    [InlineData(0, 5, -1, 4)]
    [InlineData(0, 0, 1, 0)]
    public void Step_wraps_around(int index, int count, int delta, int expected) =>
        Assert.Equal(expected, BlazorKit.Media.GalleryRules.Step(index, count, delta));

    [Theory]
    [InlineData("ArrowRight", false, 1)]
    [InlineData("ArrowLeft", false, -1)]
    [InlineData("ArrowRight", true, -1)]
    [InlineData("ArrowLeft", true, 1)]
    [InlineData("Enter", false, 0)]
    public void Arrow_keys_follow_the_reading_direction(string key, bool rtl, int expected) =>
        Assert.Equal(expected, BlazorKit.Media.GalleryRules.KeyDelta(key, rtl));

    [Theory]
    [InlineData(-80, false, 1)]
    [InlineData(80, false, -1)]
    [InlineData(80, true, 1)]
    [InlineData(-80, true, -1)]
    [InlineData(20, false, 0)]
    public void Swipes_follow_the_reading_direction(double dx, bool rtl, int expected) =>
        Assert.Equal(expected, BlazorKit.Media.GalleryRules.SwipeDelta(dx, rtl));
}
