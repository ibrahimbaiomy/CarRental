using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Bookings;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Notifications;

// D21: Western digits (0-9) and Western number punctuation in both languages, in emails, pages and invoices.
public class WesternDigitsTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;

    public WesternDigitsTests(BookingFixture fixture)
    {
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    [Fact]
    public void The_arabic_display_culture_formats_numbers_and_dates_like_the_english_one()
    {
        var ar = DisplayCultures.Arabic;

        Assert.Equal("ar-EG", ar.Name);
        Assert.Equal("1,234.50", 1234.5m.ToString("N2", ar));
        Assert.Equal("-5", (-5).ToString(ar));
        Assert.Equal("14%", 0.14m.ToString("0%", ar));
        Assert.Equal(1234.5m.ToString("N2", DisplayCultures.English), 1234.5m.ToString("N2", ar));

        var date = new DateTime(2026, 12, 3, 10, 5, 0);
        Assert.Equal("ديسمبر", date.ToString("MMMM", ar)); // Arabic names, Gregorian calendar
        Assert.Equal("3/12/2026", date.ToString("d", ar));   // no hidden direction marks
        Assert.Equal("10:05", date.ToString("HH:mm", ar));
        Assert.All(new[] { date.ToString("d", ar), date.ToString("g", ar), date.ToString("D", ar), date.ToString("F", ar) }, NoEasternDigitsOrMarks);
        Assert.True(ar.IsReadOnly);
    }

    [Fact]
    public async Task An_arabic_booking_email_shows_the_number_amounts_phone_and_dates_in_western_digits()
    {
        var customerId = await _data.LicensedCustomerAsync($"digits.{Guid.NewGuid():N}@test.local", c => c.PreferredLanguage = "ar");
        await _data.SetOpsEmailsAsync("ops@test.local"); // the operations copy shows the phone
        Result<BookingCreatedDto> result;
        try
        {
            result = await _data.Bookings().CreateAsync(new BookingRequestDto
            {
                CarId = await _data.CarAsync(1000m),
                CustomerId = customerId,
                PickupLocal = _data.LocalAt(3, 10),
                ReturnLocal = _data.LocalAt(4, 10),
                ConfirmNow = true,
            });
        }
        finally
        {
            await _data.SetOpsEmailsAsync(null);
        }

        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Code)));

        await using var db = await _data.DbAsync();
        var booking = await db.Bookings.AsNoTracking().SingleAsync(b => b.Id == result.Value.Id);
        var phone = await db.Customers.Where(c => c.Id == customerId).Select(c => c.Phone).SingleAsync();
        var email = await db.Notifications.AsNoTracking()
            .SingleAsync(n => n.RelatedEntityId == booking.Id && n.TemplateKey == NotificationTemplateKeys.BookingConfirmed);

        Assert.Equal("ar", email.Language);
        Assert.Contains("dir=\"rtl\"", email.Body);
        Assert.Contains(booking.Number, email.Body);
        Assert.Contains(booking.Number, email.Subject);
        Assert.Contains("1,140.00", email.Body); // 1000 + 14 % tax
        var opsCopy = await db.Notifications.AsNoTracking()
            .SingleAsync(n => n.RelatedEntityId == booking.Id && n.TemplateKey == NotificationTemplateKeys.BookingCreated);
        Assert.Equal("ar", opsCopy.Language); // company DefaultLanguage
        Assert.Contains(phone, opsCopy.Body);
        Assert.Contains("1,140.00", opsCopy.Body);
        NoEasternDigitsOrMarks(opsCopy.Body);
        Assert.Contains(_data.Clock.ToLocal(booking.PickupDate).ToString("yyyy", DisplayCultures.English), email.Body);
        NoEasternDigitsOrMarks(email.Body);
        NoEasternDigitsOrMarks(email.Subject);
    }

    private static void NoEasternDigitsOrMarks(string text)
    {
        // Arabic-Indic and Extended Arabic-Indic digits, Arabic decimal/thousands separators and percent, direction marks.
        var bad = text.Where(c => c is >= '٠' and <= '٬' || c is >= '۰' and <= '۹' || c is '‎' or '‏' or '؜').ToList();
        Assert.True(bad.Count == 0, $"Unexpected characters: {string.Join(" ", bad.Select(c => ((int)c).ToString("X4")))}");
    }
}
