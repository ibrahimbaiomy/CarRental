using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Billing;

/// <summary>
/// Online payments by the renter (D23, D34, D45, D50, D51). Starting a payment writes a <c>Pending</c> Online
/// payment row with a random reference (D48) and opens a gateway checkout for the amount still required.
/// </summary>
public class OnlinePaymentService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly IPaymentGateway? _gateway;

    public OnlinePaymentService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        IEnumerable<IPaymentGateway> gateways)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _gateway = gateways.FirstOrDefault();
    }

    /// <summary>False when no gateway is configured (<c>Payments:Gateway</c> = None): no online payment anywhere.</summary>
    public bool IsAvailable => _gateway is not null;

    /// <summary>
    /// What the renter can pay online now: the required amount (advance or total, D23) minus what is already
    /// paid, while the booking awaits it: Pending with a running deadline (<c>BeforeConfirmation</c>, D44), or
    /// Confirmed before pickup and before its deadline (<c>AfterConfirmation</c>, D51). Otherwise 0.
    /// </summary>
    internal static decimal OnlineAmountDue(RentalSettings settings, Booking booking, BookingMoney money, DateTimeOffset now)
    {
        var awaiting = settings.OnlinePaymentTiming switch
        {
            OnlinePaymentTiming.BeforeConfirmation => booking.Status == BookingStatus.Pending && booking.ExpiresAt > now,
            OnlinePaymentTiming.AfterConfirmation => booking.Status == BookingStatus.Confirmed && now < booking.PickupDate
                && (booking.ExpiresAt is null || booking.ExpiresAt > now),
            _ => false,
        };

        return awaiting ? Math.Max(0m, Invoicing.RequiredPayment(settings, money.Due) - money.NetPaid) : 0m;
    }

    /// <summary>
    /// Renter only, own booking (D14). Opens a checkout for <see cref="OnlineAmountDue"/>; the session ends at the
    /// booking's deadline and never later than <c>PendingExpiryMinutes</c> from now (D45).
    /// </summary>
    /// <returns>The checkout URL to send the renter to.</returns>
    public async Task<Result<string>> StartAsync(int bookingId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsInRole(AppRoles.Customer) || _currentUser.UserId is not int userId)
        {
            return Result<string>.Failure(CommonErrors.Forbidden);
        }

        if (_gateway is null)
        {
            return Result<string>.Failure(BillingErrors.OnlinePaymentUnavailable);
        }

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var booking = await db.Bookings
            .Where(b => b.Id == bookingId && b.Customer!.ApplicationUserId == userId)
            .SingleOrDefaultAsync(cancellationToken);
        if (booking is null)
        {
            return Result<string>.Failure(CommonErrors.NotFound);
        }

        var settings = await db.RentalSettings.AsNoTracking().SingleAsync(s => s.Id == RentalSettings.SingletonId, cancellationToken);
        if (settings.OnlinePaymentTiming == OnlinePaymentTiming.None)
        {
            return Result<string>.Failure(BillingErrors.OnlinePaymentUnavailable);
        }

        var now = _clock.UtcNow;
        var current = await Invoicing.CurrentAsync(db, booking.Id);
        var money = Invoicing.Money(booking, current, await Invoicing.PaymentsAsync(db, booking.Id));
        var amount = OnlineAmountDue(settings, booking, money, now);
        if (amount <= 0m)
        {
            return Result<string>.Failure(BillingErrors.NothingDue);
        }

        var payment = new Payment
        {
            BookingId = booking.Id,
            InvoiceId = current?.Id,
            Kind = PaymentKind.Payment,
            Method = PaymentMethod.Online,
            Status = PaymentStatus.Pending,
            Amount = amount,
            PaidAt = now,
            GatewayReference = Guid.NewGuid(),
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);

        var limit = now.AddMinutes(settings.PendingExpiryMinutes);
        var expiresAt = booking.ExpiresAt is DateTimeOffset deadline && deadline < limit ? deadline : limit;
        var session = await _gateway.CreateSessionAsync(new PaymentSessionRequestDto(
            payment.GatewayReference.Value, amount, PaymentCurrency.Code, expiresAt, booking.Number, "my/bookings"), cancellationToken);
        return session.CheckoutUrl;
    }
}
