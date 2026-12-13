using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Settings;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Billing;

/// <summary>
/// Invoice writing used inside booking operations (D39, D46a): every method takes the caller's context and
/// never saves, so the booking change, its invoice and its payments commit together. A booking has at most
/// one non-void invoice at a time: its Rental invoice, or its CancellationFee invoice after a cancellation or
/// no-show. Payment, DepositApplied and Refund rows follow that invoice: voiding detaches them (they stay on
/// the booking as credit) and the next invoice picks them up again. Deposit rows never go on an invoice (D40).
/// </summary>
public class Invoicing
{
    private readonly IClock _clock;

    public Invoicing(IClock clock)
    {
        _clock = clock;
    }

    /// <summary>The booking's non-void invoice with its lines, tracked (null when there is none).</summary>
    internal static async Task<Invoice?> CurrentAsync(AppDbContext db, int bookingId)
    {
        var candidates = await db.Invoices.Include(i => i.Lines)
            .Where(i => i.BookingId == bookingId && i.Status != InvoiceStatus.Void)
            .ToListAsync();

        // Tracked values win over the database: an invoice voided earlier in this operation is skipped.
        return candidates.Where(i => i.Status != InvoiceStatus.Void).OrderByDescending(i => i.Id).FirstOrDefault()
            ?? db.Invoices.Local.FirstOrDefault(i => i.BookingId == bookingId && i.Id == 0 && i.Status != InvoiceStatus.Void);
    }

    /// <summary>All payment rows of the booking, tracked.</summary>
    internal static Task<List<Payment>> PaymentsAsync(AppDbContext db, int bookingId) =>
        db.Payments.Where(p => p.BookingId == bookingId).ToListAsync();

    /// <summary>Paid toward invoices: Payment + DepositApplied − Refund (succeeded rows only).</summary>
    internal static decimal NetPaid(IEnumerable<Payment> payments) => payments.Sum(p => p.PaidEffect);

    /// <summary>Online money flagged for a refund (D34), not yet given back.</summary>
    internal static decimal OnlineToRefund(IEnumerable<Payment> payments) =>
        payments.Where(p => p.NeedsRefund && p.Status == PaymentStatus.Succeeded).Sum(p => p.Amount);

    /// <summary>Held deposit: Deposit − DepositApplied − DepositRefund (succeeded rows only, D40).</summary>
    internal static decimal DepositHeld(IEnumerable<Payment> payments) => payments
        .Where(p => p.Status == PaymentStatus.Succeeded)
        .Sum(p => p.Kind switch
        {
            PaymentKind.Deposit => p.Amount,
            PaymentKind.DepositApplied or PaymentKind.DepositRefund => -p.Amount,
            _ => 0m,
        });

    /// <summary>
    /// What the booking owes now: its current invoice's total; without an invoice the booking total while it
    /// is Pending (paid before confirmation, D39), nothing once it is cancelled, a no-show or expired.
    /// </summary>
    internal static decimal Due(Booking booking, Invoice? current) => current?.Total
        ?? (booking.Status is BookingStatus.Pending or BookingStatus.Confirmed or BookingStatus.PickedUp or BookingStatus.Completed
            ? booking.TotalAmount
            : 0m);

    /// <summary>
    /// The payment that clears a payment deadline (D23, D44): AdvancePercent of what is due (rounded, D39)
    /// with the Advance option, otherwise all of it.
    /// </summary>
    internal static decimal RequiredPayment(RentalSettings settings, decimal due) =>
        settings.OnlinePaymentAmount == OnlinePaymentAmount.Advance ? BookingPricing.Round(due * settings.AdvancePercent / 100m) : due;

    /// <summary>The booking's money picture from its current invoice and payment rows.</summary>
    internal static BookingMoney Money(Booking booking, Invoice? current, IReadOnlyCollection<Payment> payments)
    {
        var due = Due(booking, current);
        var paid = NetPaid(payments);
        return new BookingMoney(due, paid, Math.Max(0m, due - paid), Math.Max(0m, paid - due), DepositHeld(payments), OnlineToRefund(payments));
    }

    /// <summary>
    /// Adds a succeeded payment row (D39, D40). Invoice money goes on <paramref name="current"/> when there is
    /// one; deposit rows never do. The row is also added to <paramref name="payments"/> and the invoice status
    /// is recalculated from that list.
    /// </summary>
    internal Payment AddPayment(AppDbContext db, List<Payment> payments, Booking booking, Invoice? current,
        PaymentKind kind, decimal amount, PaymentMethod method, string? notes = null)
    {
        var payment = new Payment
        {
            BookingId = booking.Id,
            Kind = kind,
            Amount = amount,
            Method = method,
            Status = PaymentStatus.Succeeded,
            PaidAt = _clock.UtcNow,
            Notes = notes,
        };
        if (payment.IsInvoiceMoney && current is not null)
        {
            payment.Invoice = current;
        }

        db.Payments.Add(payment);
        payments.Add(payment);
        if (current is not null)
        {
            Recalculate(current, payments);
        }

        return payment;
    }

    /// <summary>
    /// Issues the Rental invoice from the booking's saved amounts (D11, D39): a rental line (days × daily
    /// price), a driver line when chosen, and a delivery and a collection line when chosen (D66), all taxable.
    /// Payments already on the booking are allocated.
    /// </summary>
    internal async Task<Invoice> IssueRentalAsync(AppDbContext db, Booking booking)
    {
        var lines = new List<InvoiceLine> { Line(InvoiceLineKind.Rental, booking.RentalDays, booking.DailyPrice, taxable: true) };
        if (booking.WithDriver)
        {
            lines.Add(Line(InvoiceLineKind.Driver, booking.RentalDays, booking.DriverDailyFee, taxable: true));
        }

        if (booking.WithDelivery)
        {
            lines.Add(Line(InvoiceLineKind.Delivery, 1, booking.DeliveryFee, taxable: true));
        }

        if (booking.WithCollection)
        {
            lines.Add(Line(InvoiceLineKind.Collection, 1, booking.CollectionFee, taxable: true));
        }

        return await IssueAsync(db, booking, InvoiceType.Rental, lines);
    }

    /// <summary>
    /// Extension (D28): adds the extra days to the current Rental invoice at the saved daily price and driver
    /// fee. A booking confirmed before invoices existed gets its invoice issued from the new amounts instead.
    /// </summary>
    internal async Task OnExtendedAsync(AppDbContext db, Booking booking, int previousDays)
    {
        var invoice = await CurrentRentalAsync(db, booking.Id);
        if (invoice is null)
        {
            await IssueRentalAsync(db, booking);
            return;
        }

        var extra = booking.RentalDays - previousDays;
        if (extra <= 0)
        {
            return;
        }

        var lines = new List<InvoiceLine> { Line(InvoiceLineKind.Extension, extra, booking.DailyPrice, taxable: true) };
        if (booking.WithDriver)
        {
            lines.Add(Line(InvoiceLineKind.DriverExtension, extra, booking.DriverDailyFee, taxable: true));
        }

        await AddLinesAsync(db, invoice, lines);
    }

    /// <summary>
    /// Return (D25, D39): adds the stored late fee and the staff's extra charges to the Rental invoice, which
    /// is final from then on because the booking is Completed.
    /// </summary>
    internal async Task OnReturnedAsync(AppDbContext db, Booking booking, IReadOnlyList<ExtraChargeDto> extras)
    {
        var invoice = await CurrentRentalAsync(db, booking.Id) ?? await IssueRentalAsync(db, booking);
        var lines = new List<InvoiceLine>();
        if (booking.LateFeeAmount is > 0m and var fee)
        {
            lines.Add(Line(InvoiceLineKind.LateFee, 1, fee, taxable: true));
        }

        foreach (var extra in extras)
        {
            var line = Line(InvoiceLineKind.Extra, 1, BookingPricing.Round(extra.Amount), extra.IsTaxable);
            line.Description = extra.Description.Trim();
            lines.Add(line);
        }

        if (lines.Count > 0)
        {
            await AddLinesAsync(db, invoice, lines);
        }
    }

    /// <summary>
    /// Cancellation or no-show (D24): voids the current invoice; when the stored fee is above 0 issues the
    /// CancellationFee invoice (fee line taxable per the saved flag) and moves the paid amounts onto it. Returns
    /// the part of the paid amounts the fee takes and the remainder to refund.
    /// </summary>
    internal async Task<(decimal TakenFromPaid, decimal Refund)> SettleCancellationAsync(
        AppDbContext db, Booking booking, InvoiceVoidCause cause)
    {
        await VoidCurrentAsync(db, booking.Id, cause, reason: null);

        var fee = booking.CancellationFeeAmount ?? 0m;
        var feeTotal = fee + (booking.CancellationFeeTax ?? 0m);
        if (fee > 0m)
        {
            await IssueAsync(db, booking, InvoiceType.CancellationFee,
                [Line(InvoiceLineKind.CancellationFee, 1, fee, booking.CancellationFeeTaxable)]);
        }

        var paid = Math.Max(0m, NetPaid(await PaymentsAsync(db, booking.Id)));
        var taken = Math.Min(paid, feeTotal);
        return (taken, paid - taken);
    }

    /// <summary>Voids the booking's current invoice, if any, and detaches its payments (D8, D39, D44).</summary>
    internal async Task VoidCurrentAsync(AppDbContext db, int bookingId, InvoiceVoidCause cause, string? reason)
    {
        var invoice = await CurrentAsync(db, bookingId);
        if (invoice is null)
        {
            return;
        }

        invoice.Status = InvoiceStatus.Void;
        invoice.VoidedAt = _clock.UtcNow;
        invoice.VoidCause = cause;
        invoice.VoidReason = reason;
        foreach (var payment in await PaymentsAsync(db, bookingId))
        {
            if (BelongsTo(payment, invoice))
            {
                payment.InvoiceId = null;
                payment.Invoice = null;
            }
        }
    }

    /// <summary>Recomputes subtotal, tax (once over the taxable lines, D39), total and paid status.</summary>
    internal static void Recalculate(Invoice invoice, IEnumerable<Payment> bookingPayments)
    {
        var lines = invoice.Lines.Where(l => !l.IsDeleted).ToList();
        invoice.Subtotal = lines.Sum(l => l.Amount);
        invoice.TaxAmount = BookingPricing.Round(lines.Where(l => l.IsTaxable).Sum(l => l.Amount) * invoice.TaxPercent / 100m);
        invoice.Total = invoice.Subtotal + invoice.TaxAmount;
        if (invoice.Status == InvoiceStatus.Void)
        {
            return;
        }

        var paid = bookingPayments.Where(p => BelongsTo(p, invoice)).Sum(p => p.PaidEffect);
        invoice.Status = paid >= invoice.Total ? InvoiceStatus.Paid
            : paid > 0m ? InvoiceStatus.PartiallyPaid
            : InvoiceStatus.Issued;
    }

    internal static bool BelongsTo(Payment payment, Invoice invoice) =>
        ReferenceEquals(payment.Invoice, invoice) || (invoice.Id != 0 && payment.InvoiceId == invoice.Id);

    private static async Task<Invoice?> CurrentRentalAsync(AppDbContext db, int bookingId)
    {
        var invoice = await CurrentAsync(db, bookingId);
        return invoice?.Type == InvoiceType.Rental ? invoice : null;
    }

    private static async Task AddLinesAsync(AppDbContext db, Invoice invoice, IEnumerable<InvoiceLine> lines)
    {
        var order = invoice.Lines.Count == 0 ? 0 : invoice.Lines.Max(l => l.SortOrder);
        foreach (var line in lines)
        {
            line.SortOrder = ++order;
            invoice.Lines.Add(line);
        }

        Recalculate(invoice, await PaymentsAsync(db, invoice.BookingId));
    }

    /// <summary>Issues an invoice with the given lines (corrections, D8); payments without an invoice move onto it.</summary>
    internal async Task<Invoice> IssueAsync(AppDbContext db, Booking booking, InvoiceType type, List<InvoiceLine> lines)
    {
        var customer = await db.Customers.AsNoTracking()
            .Where(c => c.Id == booking.CustomerId)
            .Select(c => new { c.FullName, c.Phone, c.NationalId })
            .SingleAsync();
        var company = await db.RentalSettings.AsNoTracking().SingleAsync(s => s.Id == RentalSettings.SingletonId);

        for (var i = 0; i < lines.Count; i++)
        {
            lines[i].SortOrder = i + 1;
        }

        var invoice = new Invoice
        {
            Number = await InvoiceNumbers.NextAsync(db, _clock.Today.Year),
            Type = type,
            BookingId = booking.Id,
            CustomerId = booking.CustomerId,
            IssueDate = _clock.UtcNow,
            CustomerName = customer.FullName,
            CustomerPhone = customer.Phone,
            CustomerNationalId = customer.NationalId,
            CompanyNameAr = company.CompanyNameAr,
            CompanyNameEn = company.CompanyNameEn,
            CompanyPhone = company.CompanyPhone,
            CompanyEmail = company.CompanyEmail,
            CompanyAddress = company.CompanyAddress,
            TaxRegistrationNumber = company.TaxRegistrationNumber,
            CompanyLogoPath = company.LogoPath,
            TaxPercent = booking.TaxPercent,
            Lines = lines,
        };
        db.Invoices.Add(invoice);

        var payments = await PaymentsAsync(db, booking.Id);
        foreach (var payment in payments.Where(p => p.IsInvoiceMoney && p.InvoiceId is null && p.Invoice is null))
        {
            payment.Invoice = invoice;
        }

        Recalculate(invoice, payments);
        return invoice;
    }

    internal static InvoiceLine Line(InvoiceLineKind kind, int quantity, decimal unitPrice, bool taxable) => new()
    {
        Kind = kind,
        Quantity = quantity,
        UnitPrice = unitPrice,
        Amount = quantity * unitPrice,
        IsTaxable = taxable,
    };
}

/// <summary>
/// Due = current invoice total (or the booking total while Pending); NetPaid = Payment + DepositApplied −
/// Refund; BalanceDue and RefundDue are the shortfall and the excess; DepositHeld is the deposit still held;
/// OnlineToRefund is online money flagged NeedsRefund (D34), apart from all of these.
/// </summary>
public sealed record BookingMoney(decimal Due, decimal NetPaid, decimal BalanceDue, decimal RefundDue, decimal DepositHeld, decimal OnlineToRefund);
