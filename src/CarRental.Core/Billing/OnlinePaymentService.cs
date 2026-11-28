using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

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
    private readonly BookingService _bookings;
    private readonly ILogger<OnlinePaymentService> _logger;

    public OnlinePaymentService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        IEnumerable<IPaymentGateway> gateways,
        BookingService bookings,
        ILogger<OnlinePaymentService> logger)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _gateway = gateways.FirstOrDefault();
        _bookings = bookings;
        _logger = logger;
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


    // ---------- webhook ----------

    /// <summary>
    /// Handles a verified webhook notice (D34, D45): the transaction is read from the gateway (status, amount,
    /// currency; the payload is never trusted) and matched to its payment row by reference. Idempotent: a
    /// transaction already applied changes nothing; parallel deliveries are serialized by the row versions and
    /// the loser re-reads and finds it applied. System work: no user.
    /// </summary>
    public async Task<WebhookOutcome> ProcessAsync(string transactionId, CancellationToken cancellationToken = default)
    {
        if (_gateway is null)
        {
            return WebhookOutcome.Ignored;
        }

        var transaction = await _gateway.GetTransactionAsync(transactionId, cancellationToken);
        if (transaction is null)
        {
            _logger.LogWarning("Payment webhook for a transaction the gateway does not know; ignored");
            return WebhookOutcome.Ignored;
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await ProcessOnceAsync(transaction, cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3)
            {
                // Another delivery, a staff payment or the expiry job changed the rows: read them again.
            }
            catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex))
            {
                return WebhookOutcome.Duplicate; // the same transaction id was stored by a parallel delivery
            }
        }
    }

    private async Task<WebhookOutcome> ProcessOnceAsync(GatewayTransactionDto transaction, CancellationToken cancellationToken)
    {
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Payments.AnyAsync(p => p.GatewayTransactionId == transaction.TransactionId, cancellationToken))
        {
            return WebhookOutcome.Duplicate;
        }

        var payment = await db.Payments.SingleOrDefaultAsync(p => p.GatewayReference == transaction.Reference, cancellationToken);
        if (payment is null)
        {
            _logger.LogWarning("Payment webhook for an unknown reference; ignored");
            return WebhookOutcome.Ignored;
        }

        if (transaction.Status == GatewayTransactionStatus.Pending
            || (payment.Status != PaymentStatus.Pending && transaction.Status == GatewayTransactionStatus.Failed))
        {
            return WebhookOutcome.Ignored; // not final yet, or a failed retry of a session that already ended
        }

        var carId = await db.Bookings.Where(b => b.Id == payment.BookingId).Select(b => b.CarId).SingleAsync(cancellationToken);
        await using var dbTransaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var car = await CarAvailability.LockCarAsync(db, carId, cancellationToken);
        var booking = await db.Bookings.SingleAsync(b => b.Id == payment.BookingId, cancellationToken);
        if (booking.CarId != carId)
        {
            throw new DbUpdateConcurrencyException("The booking moved to another car; read again.");
        }

        var now = _clock.UtcNow;
        if (payment.Status != PaymentStatus.Pending)
        {
            // A second successful transaction for a session that already ended: money to give back (D45).
            payment = new Payment
            {
                BookingId = booking.Id,
                Kind = PaymentKind.Payment,
                Method = PaymentMethod.Online,
                Status = PaymentStatus.Pending,
                Amount = transaction.Amount,
            };
            db.Payments.Add(payment);
        }

        payment.GatewayTransactionId = transaction.TransactionId;
        payment.PaidAt = now;
        if (transaction.Status == GatewayTransactionStatus.Failed)
        {
            payment.Status = PaymentStatus.Failed;
            return await CommitAsync(db, dbTransaction, booking, WebhookOutcome.Failed, cancellationToken);
        }

        var settings = await BookingService.SettingsAsync(db, cancellationToken);
        var current = await Invoicing.CurrentAsync(db, booking.Id);
        var payments = await Invoicing.PaymentsAsync(db, booking.Id);
        var before = Invoicing.Money(booking, current, payments);
        db.Entry(booking).State = EntityState.Modified; // the booking's version serializes this with staff payments and the expiry job

        // D45 (1): what the gateway says must match what this session asked for; the booking must still take it.
        var lapsed = booking.Status == BookingStatus.Expired
            || (booking.Status is BookingStatus.Pending or BookingStatus.Confirmed && booking.ExpiresAt <= now);
        var reason = transaction.Currency != PaymentCurrency.Code || transaction.Amount != payment.Amount || payment.GatewayReference is null
            ? NeedsRefundReason.AmountOrCurrency
            : booking.Status is not (BookingStatus.Pending or BookingStatus.Confirmed or BookingStatus.Expired)
                ? NeedsRefundReason.NotAwaitingPayment
                : !lapsed && payment.Amount > before.BalanceDue
                    ? NeedsRefundReason.AlreadyPaid
                    : (NeedsRefundReason?)null;
        if (reason is not null)
        {
            return await NeedsRefundAsync(db, dbTransaction, booking, payment, transaction, reason.Value, cancellationToken);
        }

        if (!lapsed)
        {
            Apply(payment, current, payments);
            await _bookings.NotifyPaymentReceivedAsync(db, booking, payment.Amount);
            var outcome = Invoicing.NetPaid(payments) >= Invoicing.RequiredPayment(settings, before.Due)
                ? await RequiredPaymentReceivedAsync(db, booking, car, settings)
                : WebhookOutcome.Accepted;
            return await CommitAsync(db, dbTransaction, booking, outcome, cancellationToken);
        }

        // D45 (2): a late payment is accepted only if the booking could be confirmed now, lead time included.
        var errors = await _bookings.LatePaymentRuleErrorsAsync(db, booking, car, settings);
        if (errors.Count > 0)
        {
            _logger.LogInformation("Late online payment for booking {Number} not accepted: {Errors}", booking.Number, string.Join(", ", errors.Select(e => e.Code)));
            return await NeedsRefundAsync(db, dbTransaction, booking, payment, transaction, NeedsRefundReason.Late, cancellationToken);
        }

        // An invoice voided on expiry stays void: the payment waits for the one confirmation issues (D51).
        var voided = booking.Status == BookingStatus.Expired && booking.ExpiredFromStatus == BookingStatus.Confirmed;
        Apply(payment, voided ? null : current, payments);
        await _bookings.NotifyPaymentReceivedAsync(db, booking, payment.Amount);
        var fromConfirmed = booking.Status == BookingStatus.Confirmed || booking.ExpiredFromStatus == BookingStatus.Confirmed;
        if (fromConfirmed || settings.ConfirmationMode == ConfirmationMode.AutoOnPayment)
        {
            await _bookings.ConfirmAfterPaymentAsync(db, booking);
            return await CommitAsync(db, dbTransaction, booking, WebhookOutcome.Confirmed, cancellationToken);
        }

        // Expired from Pending with manual confirmation: back to paid Pending for staff (D50), never better than on time.
        booking.Status = BookingStatus.Pending;
        booking.ExpiredFromStatus = null;
        await _bookings.OnRequiredPaymentReceivedAsync(db, booking);
        return await CommitAsync(db, dbTransaction, booking, WebhookOutcome.Accepted, cancellationToken);
    }

    /// <summary>The payment now counts toward the invoice (or waits for the next one when there is none).</summary>
    private static void Apply(Payment payment, Invoice? current, List<Payment> payments)
    {
        payment.Status = PaymentStatus.Succeeded;
        payment.InvoiceId = current?.Id;
        payment.Invoice = current;
        if (current is not null)
        {
            Invoicing.Recalculate(current, payments);
        }
    }

    /// <summary>
    /// The required payment is in on time (D50): with <c>AutoOnPayment</c> a Pending booking is confirmed when
    /// the confirm rules pass; otherwise (or when a rule fails) the deadline is cleared and a Pending booking
    /// waits for staff, who are told.
    /// </summary>
    private async Task<WebhookOutcome> RequiredPaymentReceivedAsync(AppDbContext db, Booking booking, Fleet.Car? car, RentalSettings settings)
    {
        if (booking.Status == BookingStatus.Pending && settings.ConfirmationMode == ConfirmationMode.AutoOnPayment
            && (await _bookings.ConfirmRuleErrorsForPaymentAsync(db, booking, car, settings, late: false)).Count == 0)
        {
            await _bookings.ConfirmAfterPaymentAsync(db, booking);
            return WebhookOutcome.Confirmed;
        }

        await _bookings.OnRequiredPaymentReceivedAsync(db, booking);
        return WebhookOutcome.Accepted;
    }

    /// <summary>
    /// D45: the money stays recorded as received but counts toward nothing; it is flagged for a refund in the
    /// gateway dashboard and operations are told. No automatic confirmation.
    /// </summary>
    private async Task<WebhookOutcome> NeedsRefundAsync(AppDbContext db, IDbContextTransaction dbTransaction, Booking booking, Payment payment,
        GatewayTransactionDto transaction, NeedsRefundReason reason, CancellationToken cancellationToken)
    {
        payment.Status = PaymentStatus.Succeeded;
        payment.Amount = transaction.Amount;
        payment.InvoiceId = null;
        payment.NeedsRefund = true;
        payment.Notes = transaction.Currency == PaymentCurrency.Code ? reason.ToString() : $"{reason} ({transaction.Currency})";
        _logger.LogWarning("Online payment for booking {Number} needs a refund: {Reason}", booking.Number, reason);
        await _bookings.NotifyPaymentNeedsRefundAsync(db, booking, transaction.Amount);
        return await CommitAsync(db, dbTransaction, booking, WebhookOutcome.NeedsRefund, cancellationToken);
    }

    private async Task<WebhookOutcome> CommitAsync(AppDbContext db, IDbContextTransaction dbTransaction, Booking booking,
        WebhookOutcome outcome, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        await dbTransaction.CommitAsync(cancellationToken);
        await _bookings.RefreshCarAsync(booking.CarId);
        return outcome;
    }
}

/// <summary>What a webhook did, for the log (the gateway gets 200 for all of them).</summary>
public enum WebhookOutcome
{
    /// <summary>Recorded as paid (the booking may now wait for staff as paid Pending).</summary>
    Accepted,

    /// <summary>Recorded as paid and the booking confirmed (AutoOnPayment, or a late payment of a confirmed booking).</summary>
    Confirmed,

    /// <summary>The gateway reports the payment failed; the booking is unchanged.</summary>
    Failed,

    /// <summary>This transaction was already applied.</summary>
    Duplicate,

    /// <summary>Unknown transaction or reference, or not final yet.</summary>
    Ignored,

    /// <summary>Money received that cannot be accepted: flagged <see cref="Payment.NeedsRefund"/>, operations told (D45).</summary>
    NeedsRefund,
}

/// <summary>Why an online payment was flagged for a refund; kept in the payment notes.</summary>
public enum NeedsRefundReason
{
    /// <summary>Late, and the booking could not be confirmed any more (car taken, pickup too close, rules).</summary>
    Late,

    /// <summary>Amount or currency differ from the session, or a second transaction for an ended session.</summary>
    AmountOrCurrency,

    /// <summary>The booking was cancelled, completed or picked up meanwhile.</summary>
    NotAwaitingPayment,

    /// <summary>The booking was paid meanwhile (for example in cash).</summary>
    AlreadyPaid,
}
