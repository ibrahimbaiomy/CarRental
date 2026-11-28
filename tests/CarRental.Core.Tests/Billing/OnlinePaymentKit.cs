using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Billing;

/// <summary>Online payment test steps: settings, renters, bookings, a started checkout and the gateway's answer.</summary>
public sealed class OnlinePaymentKit
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public OnlinePaymentKit(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
    }

    public OnlinePaymentService Online() => _core.CreateScope().ServiceProvider.GetRequiredService<OnlinePaymentService>();

    public BillingService Billing() => _core.CreateScope().ServiceProvider.GetRequiredService<BillingService>();

    public Task SettingsAsync(OnlinePaymentTiming timing, OnlinePaymentAmount amount = OnlinePaymentAmount.Total, decimal advance = 0m,
        ConfirmationMode mode = ConfirmationMode.Manual) => _data.UpdateSettingsAsync(s =>
    {
        s.OnlinePaymentTiming = timing;
        s.OnlinePaymentAmount = amount;
        s.AdvancePercent = advance;
        s.ConfirmationMode = mode;
        s.ConfirmedPaymentDueHours = 24;
        s.PendingExpiryMinutes = 30;
        s.MinLeadTimeMinutes = 120;
    });

    public Task ResetAsync()
    {
        _data.ActAsStaff();
        return SettingsAsync(OnlinePaymentTiming.None);
    }

    public async Task<(int CustomerId, int UserId)> RenterAsync(bool licensed = true)
    {
        var renter = await _data.RenterAsync();
        if (licensed)
        {
            await using var db = await _data.DbAsync();
            var c = await db.Customers.SingleAsync(x => x.Id == renter.CustomerId);
            c.NationalId = "29001019" + Random.Shared.Next(100_000, 999_999);
            c.LicenseNumber = "LR-" + Random.Shared.Next(100_000, 999_999);
            c.LicenseExpiry = _data.Clock.Today.AddYears(3);
            c.DateOfBirth = new DateOnly(1990, 1, 1);
            await db.SaveChangesAsync();
        }

        return renter;
    }

    /// <summary>Staff "Confirm now" for the renter: 1000 + 14 % = 1140, pickup in <paramref name="days"/> days.</summary>
    public async Task<int> ConfirmedAsync(int customerId, int days = 3, int? carId = null)
    {
        _data.ActAsStaff();
        var result = await _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = carId ?? await _data.CarAsync(1000m),
            CustomerId = customerId,
            PickupLocal = _data.LocalAt(days, 10),
            ReturnLocal = _data.LocalAt(days + 1, 10),
            ConfirmNow = true,
        });
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Code)));
        return result.Value.Id;
    }

    /// <summary>The renter's own online request (Pending), 1140.</summary>
    public async Task<int> RequestAsync(int userId, int days = 3, int? carId = null)
    {
        _data.ActAsRenter(userId);
        var result = await _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = carId ?? await _data.CarAsync(1000m),
            PickupLocal = _data.LocalAt(days, 10),
            ReturnLocal = _data.LocalAt(days + 1, 10),
        });
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Code)));
        return result.Value.Id;
    }

    /// <summary>The renter starts a checkout; returns the session the gateway was asked for.</summary>
    public async Task<PaymentSessionRequestDto> StartAsync(int userId, int bookingId)
    {
        _data.ActAsRenter(userId);
        var started = await Online().StartAsync(bookingId);
        Assert.True(started.IsSuccess, string.Join(", ", started.Errors.Select(e => e.Code)));
        return _core.PaymentGateway.Sessions.Last();
    }

    /// <summary>The gateway records a transaction for the session (by default: paid in full, EGP).</summary>
    public string Transaction(PaymentSessionRequestDto session, GatewayTransactionStatus status = GatewayTransactionStatus.Succeeded,
        decimal? amount = null, string currency = PaymentCurrency.Code)
    {
        var id = $"tx_{Guid.NewGuid():N}";
        _core.PaymentGateway.Transactions[id] = new GatewayTransactionDto(id, session.Reference, status, amount ?? session.Amount, currency);
        return id;
    }

    public Task<WebhookOutcome> WebhookAsync(string transactionId) => Online().ProcessAsync(transactionId);

    public async Task<Payment> PaymentAsync(Guid reference)
    {
        await using var db = await _data.DbAsync();
        return await db.Payments.AsNoTracking().SingleAsync(p => p.GatewayReference == reference);
    }

    public async Task<BookingMoney> MoneyAsync(int bookingId)
    {
        _data.ActAsStaff(CarRental.Core.Users.AppRoles.Accountant);
        return (await Billing().GetBookingBillingAsync(bookingId)).Value.Money;
    }
}
