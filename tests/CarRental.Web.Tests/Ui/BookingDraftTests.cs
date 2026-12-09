using CarRental.Core.Bookings;
using CarRental.Web.Infrastructure.Bookings;

namespace CarRental.Web.Tests.Ui;

/// <summary>The booking page choices kept in the browser (D67): read back defensively, back links without personal data.</summary>
public class BookingDraftTests
{
    [Fact]
    public void A_stored_draft_is_read_back_with_its_texts_cut_to_the_field_limits()
    {
        var json = $$"""{"pickup":"2030-01-10T10:00","return":"2030-01-12T10:00","withDriver":true,"withDelivery":true,"deliveryAddress":"{{new string('a', BookingRules.AddressMaxLength + 5)}}","notes":"Child seat"}""";

        var draft = BookingDraft.Parse(json)!;

        Assert.Equal(("2030-01-10T10:00", "2030-01-12T10:00", true, true, false), (draft.Pickup, draft.Return, draft.WithDriver, draft.WithDelivery, draft.WithCollection));
        Assert.Equal(BookingRules.AddressMaxLength, draft.DeliveryAddress!.Length);
        Assert.Equal("Child seat", draft.Notes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[1,2]")]
    public void Anything_unreadable_is_no_draft(string? json) => Assert.Null(BookingDraft.Parse(json));

    [Fact]
    public void The_page_to_come_back_to_has_the_slug_and_the_dates_only()
    {
        Assert.Equal("/book/kia-rio-2024", BookingDraft.PagePath("kia-rio-2024", null, null));
        Assert.Equal("/book/kia-rio-2024?pickup=2030-01-10T10%3A00&return=2030-01-12T09%3A30",
            BookingDraft.PagePath("kia-rio-2024", new DateTime(2030, 1, 10, 10, 0, 0), new DateTime(2030, 1, 12, 9, 30, 0)));
    }
}
