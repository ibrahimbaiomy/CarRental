using CarRental.Core.Common.Validation;

namespace CarRental.Core.Billing;

public static class BillingErrors
{
    public const string ExtraDescriptionRequired = "Billing.ExtraDescriptionRequired";
    public const string ExtraAmountInvalid = "Billing.ExtraAmountInvalid";
    public const string TooManyExtras = "Billing.TooManyExtras";
    public const string MethodNotAllowed = "Billing.MethodNotAllowed";
    public const string AmountInvalid = "Billing.AmountInvalid";
    public const string NothingDue = "Billing.NothingDue";
    public const string AmountAboveBalance = "Billing.AmountAboveBalance";
    public const string NothingToRefund = "Billing.NothingToRefund";
    public const string AmountAboveRefundable = "Billing.AmountAboveRefundable";
    public const string InvoiceVoid = "Billing.InvoiceVoid";
    public const string ReasonRequired = "Billing.ReasonRequired";
    public const string LineInvalid = "Billing.LineInvalid";
    public const string TooManyLines = "Billing.TooManyLines";
}

/// <summary>An extra charge staff add at return (damage, cleaning, ...), billed on the rental invoice (D39).</summary>
public class ExtraChargeDto
{
    public const int MaxPerReturn = 20;

    [RequiredField]
    [TextLength(200)]
    public string Description { get; set; } = string.Empty;

    [RangeField(0.01, 1_000_000)]
    public decimal Amount { get; set; }

    public bool IsTaxable { get; set; } = true;
}

/// <summary>A cash or card payment recorded by staff toward the booking's invoice (D39).</summary>
public class PaymentRecordDto
{
    [RangeField(0.01, 10_000_000)]
    public decimal Amount { get; set; }

    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    [TextLength(500)]
    public string? Notes { get; set; }
}

/// <summary>
/// A manual refund of paid money (D24): cash, card, or Online once it was refunded in the gateway's
/// dashboard (Session 7).
/// </summary>
public class RefundRecordDto
{
    [RangeField(0.01, 10_000_000)]
    public decimal Amount { get; set; }

    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    [TextLength(500)]
    public string? Notes { get; set; }
}

/// <summary>One line of a corrected invoice (D8).</summary>
public class InvoiceLineEditDto
{
    public InvoiceLineKind Kind { get; set; } = InvoiceLineKind.Extra;

    [TextLength(200)]
    public string? Description { get; set; }

    [RangeField(1, 9999)]
    public int Quantity { get; set; } = 1;

    [RangeField(0, 1_000_000)]
    public decimal UnitPrice { get; set; }

    public bool IsTaxable { get; set; } = true;
}

/// <summary>Void with a reason and issue a corrected invoice with these lines (D8).</summary>
public class InvoiceReissueDto
{
    public const int MaxLines = 50;

    [RequiredField]
    [TextLength(500)]
    public string Reason { get; set; } = string.Empty;

    public List<InvoiceLineEditDto> Lines { get; set; } = [];
}

public sealed record InvoiceSummaryDto(
    int Id,
    string Number,
    InvoiceType Type,
    InvoiceStatus Status,
    DateTimeOffset IssueDate,
    decimal Total,
    decimal Paid,
    InvoiceVoidCause? VoidCause,
    string? VoidReason);

public sealed record PaymentDto(
    int Id,
    PaymentKind Kind,
    PaymentMethod Method,
    PaymentStatus Status,
    decimal Amount,
    DateTimeOffset PaidAt,
    string? InvoiceNumber,
    string? RecordedBy,
    string? Notes,
    bool NeedsRefund);

/// <summary>A booking's invoices, payments and balances for the staff booking popup.</summary>
public sealed record BookingBillingDto(
    int BookingId,
    byte[] BookingRowVersion,
    decimal DepositAmount,
    BookingMoney Money,
    IReadOnlyList<InvoiceSummaryDto> Invoices,
    IReadOnlyList<PaymentDto> Payments,
    bool CanRecordPayment,
    bool CanRecordCard,
    bool CanRefund,
    bool CanCorrect);
