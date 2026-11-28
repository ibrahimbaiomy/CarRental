using CarRental.Core.Bookings;
using CarRental.Core.Common;

namespace CarRental.Core.Billing;

public enum PaymentMethod
{
    Cash,
    Card,
    Online,
}

/// <summary>
/// D40: Payment and DepositApplied pay invoices; Deposit is held money (never on an invoice);
/// Refund returns paid money; DepositRefund returns held deposit.
/// </summary>
public enum PaymentKind
{
    Payment,
    Deposit,
    DepositApplied,
    Refund,
    DepositRefund,
}

public enum PaymentStatus
{
    Pending,
    Succeeded,
    Failed,

    /// <summary>Online money flagged <c>NeedsRefund</c> and given back in the gateway dashboard (D45).</summary>
    Refunded,
}

/// <summary>
/// Money in or out for a booking. <see cref="BookingId"/> is always set; <see cref="InvoiceId"/> is the
/// booking's current invoice for Payment, DepositApplied and Refund rows (null while no invoice exists,
/// D39), and always null for Deposit and DepositRefund (D40). Amounts are positive; the kind gives the sign.
/// </summary>
public class Payment : BaseEntity<int>
{
    public int BookingId { get; set; }

    public Booking? Booking { get; set; }

    public int? InvoiceId { get; set; }

    public Invoice? Invoice { get; set; }

    public decimal Amount { get; set; }

    public PaymentMethod Method { get; set; }

    public PaymentKind Kind { get; set; }

    public PaymentStatus Status { get; set; } = PaymentStatus.Succeeded;

    /// <summary>Random reference sent to the gateway for an Online payment (D48); never the booking id.</summary>
    public Guid? GatewayReference { get; set; }

    public string? GatewayTransactionId { get; set; }

    public DateTimeOffset PaidAt { get; set; }

    /// <summary>
    /// Online money received that could not be accepted (D45: late and not confirmable, another amount or
    /// currency, or the booking paid or closed meanwhile). It counts toward nothing until it is refunded.
    /// </summary>
    public bool NeedsRefund { get; set; }

    public string? Notes { get; set; }

    /// <summary>True for rows that pay or reverse invoice amounts (they follow the current invoice).</summary>
    public bool IsInvoiceMoney => Kind is PaymentKind.Payment or PaymentKind.DepositApplied or PaymentKind.Refund;

    /// <summary>Signed effect on the amount paid toward invoices (0 for deposit rows, unsucceeded rows and money to refund).</summary>
    public decimal PaidEffect => Status != PaymentStatus.Succeeded || NeedsRefund
        ? 0m
        : Kind switch
        {
            PaymentKind.Payment or PaymentKind.DepositApplied => Amount,
            PaymentKind.Refund => -Amount,
            _ => 0m,
        };
}
