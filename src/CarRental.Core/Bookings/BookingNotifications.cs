using System.Globalization;
using CarRental.Core.Alerts;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>
/// Booking emails written into the caller's context, so they commit with the change (D33, D46a).
/// The renter gets their PreferredLanguage; operations get the company's DefaultLanguage. Dates are
/// shown in company-local time (D52). A customer without an email gets nothing. Operations emails carry an
/// "Open bookings" button to the staff bookings page (D33).
/// </summary>
public sealed class BookingNotifications
{
    /// <summary>The staff bookings page, linked from every booking email to operations.</summary>
    public const string OperationsPage = "admin/bookings";

    private readonly NotificationOutbox _outbox;
    private readonly IClock _clock;
    private readonly IAccountLinkBuilder _links;

    public BookingNotifications(NotificationOutbox outbox, IClock clock, IAccountLinkBuilder links)
    {
        _outbox = outbox;
        _clock = clock;
        _links = links;
    }

    /// <param name="amount">Shown as {{Amount}} (for example the payment received).</param>
    internal async Task ToRenterAsync(AppDbContext db, Booking booking, string templateKey, decimal? amount = null)
    {
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == booking.CustomerId);
        if (string.IsNullOrWhiteSpace(customer.Email))
        {
            return;
        }

        var language = Languages.OrDefault(customer.PreferredLanguage);
        await _outbox.EnqueueEmailAsync(db, templateKey, language, customer.Email,
            await ValuesAsync(db, booking, customer, language, amount), nameof(Booking), booking.Id);
    }

    /// <param name="amount">Shown as {{Amount}} (for example a payment to refund).</param>
    internal async Task ToOperationsAsync(AppDbContext db, Booking booking, string templateKey, decimal? amount = null)
    {
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == booking.CustomerId);

        // D72: the in-app alert for staff, written whether or not operations emails are set.
        var car = await db.Cars.AsNoTracking().IgnoreQueryFilters()
            .Where(c => c.Id == booking.CarId)
            .Select(c => new { Label = c.Make + " " + c.Model, c.PlateNumber })
            .SingleAsync();
        await StaffAlertWriter.AddAsync(db, new StaffAlert
        {
            Kind = AlertKind(templateKey),
            BookingId = booking.Id,
            Number = booking.Number,
            CustomerName = customer.FullName,
            CarLabel = car.Label,
            Plate = car.PlateNumber,
            Amount = amount,
        });

        var (recipients, language) = await OperationsRecipients.LoadAsync(db);
        if (recipients.Count == 0)
        {
            return;
        }

        var values = await ValuesAsync(db, booking, customer, language, amount);
        values[EmailRenderer.LinkPlaceholder] = _links.PageUrl(OperationsPage) ?? string.Empty;
        foreach (var recipient in recipients)
        {
            await _outbox.EnqueueEmailAsync(db, templateKey, language, recipient, values, nameof(Booking), booking.Id);
        }
    }

    private static StaffAlertKind AlertKind(string templateKey) => templateKey switch
    {
        NotificationTemplateKeys.BookingCreated => StaffAlertKind.BookingCreated,
        NotificationTemplateKeys.BookingPaidAwaitingConfirmation => StaffAlertKind.BookingPaidAwaitingConfirmation,
        NotificationTemplateKeys.PaymentNeedsRefund => StaffAlertKind.PaymentNeedsRefund,
        NotificationTemplateKeys.BookingOverdue => StaffAlertKind.BookingOverdue,
        _ => throw new ArgumentOutOfRangeException(nameof(templateKey), templateKey, "Not an operations event."),
    };

    private async Task<Dictionary<string, string>> ValuesAsync(AppDbContext db, Booking booking, Customer customer, string language, decimal? amount = null)
    {
        var culture = DisplayCultures.For(language);
        var car = await db.Cars.AsNoTracking().IgnoreQueryFilters()
            .Where(c => c.Id == booking.CarId)
            .Select(c => new { c.Make, c.Model, c.PlateNumber })
            .SingleAsync();
        var currency = language == Languages.English ? "EGP" : "ج.م";
        string Money(decimal amount) => $"{amount.ToString("N2", culture)} {currency}";
        string When(DateTimeOffset utc) => _clock.ToLocal(utc).ToString("dddd d MMMM yyyy HH:mm", culture);

        return new Dictionary<string, string>
        {
            ["FullName"] = customer.FullName,
            ["Customer"] = customer.FullName,
            ["Phone"] = customer.Phone,
            ["Number"] = booking.Number,
            ["Car"] = $"{car.Make} {car.Model} ({car.PlateNumber})",
            ["Pickup"] = When(booking.PickupDate),
            ["Return"] = When(booking.ReturnDate),
            ["Total"] = Money(booking.TotalAmount),
            ["Fee"] = Money((booking.CancellationFeeAmount ?? 0m) + (booking.CancellationFeeTax ?? 0m)),
            ["Amount"] = Money(amount ?? 0m),
            ["Deadline"] = booking.ExpiresAt is DateTimeOffset deadline ? When(deadline) : string.Empty,
            // D66: a whole line with its label, empty (and so left out) when the trip was not chosen.
            ["Delivery"] = booking.WithDelivery
                ? (language == Languages.English ? "Delivery to: " : "التوصيل إلى: ") + booking.DeliveryAddress
                : string.Empty,
            ["Collection"] = booking.WithCollection
                ? (language == Languages.English ? "Collection from: " : "الاستلام من: ") + booking.CollectionAddress
                : string.Empty,
        };
    }
}
