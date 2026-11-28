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
    public const string OnlinePaymentUnavailable = "Billing.OnlinePaymentUnavailable";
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

public sealed record InvoiceLineDto(InvoiceLineKind Kind, string? Description, int Quantity, decimal UnitPrice, decimal Amount, bool IsTaxable);

public sealed record InvoicePaymentDto(PaymentKind Kind, PaymentMethod Method, decimal Amount, DateTimeOffset PaidAt);

/// <summary>
/// An invoice as printed (ar/en): the snapshots taken at issue (D11), the lines, and what was paid on it.
/// <see cref="Paid"/> is Payment + DepositApplied − Refund on this invoice; the deposit itself is never on it (D40).
/// </summary>
public sealed class InvoiceDto
{
    public int Id { get; init; }

    public string Number { get; init; } = string.Empty;

    public InvoiceType Type { get; init; }

    public InvoiceStatus Status { get; init; }

    public DateTimeOffset IssueDate { get; init; }

    public string BookingNumber { get; init; } = string.Empty;

    public DateTimeOffset PickupDate { get; init; }

    public DateTimeOffset ReturnDate { get; init; }

    public string CarName { get; init; } = string.Empty;

    public string? PlateNumber { get; init; }

    public int? LateHours { get; init; }

    public string CustomerName { get; init; } = string.Empty;

    public string? CustomerPhone { get; init; }

    public string? CustomerNationalId { get; init; }

    public string? CompanyNameAr { get; init; }

    public string? CompanyNameEn { get; init; }

    public string? CompanyPhone { get; init; }

    public string? CompanyEmail { get; init; }

    public string? CompanyAddress { get; init; }

    public string? TaxRegistrationNumber { get; init; }

    public string? CompanyLogoPath { get; init; }

    public decimal TaxPercent { get; init; }

    public decimal Subtotal { get; init; }

    public decimal TaxAmount { get; init; }

    public decimal Total { get; init; }

    public decimal Paid { get; init; }

    public decimal Balance => Status == InvoiceStatus.Void ? 0m : Math.Max(0m, Total - Paid);

    public DateTimeOffset? VoidedAt { get; init; }

    public InvoiceVoidCause? VoidCause { get; init; }

    public string? VoidReason { get; init; }

    public IReadOnlyList<InvoiceLineDto> Lines { get; init; } = [];

    public IReadOnlyList<InvoicePaymentDto> Payments { get; init; } = [];

    public byte[] RowVersion { get; init; } = [];

    /// <summary>Staff only: the viewer may correct it (void + reissue, D8).</summary>
    public bool CanCorrect { get; init; }
}

/// <summary>Staff invoice list filter; filters and paging may sit in the query string (no ids, D48).</summary>
public sealed class InvoiceFilterDto
{
    /// <summary>Invoice or booking number, or customer name.</summary>
    [TextLength(100)]
    public string? Search { get; set; }

    public InvoiceStatus? Status { get; set; }

    public InvoiceType? Type { get; set; }

    public DateOnly? IssuedFrom { get; set; }

    public DateOnly? IssuedTo { get; set; }

    public Common.PageRequest Page { get; set; } = new();
}

public sealed record InvoiceListDto(
    int Id,
    string Number,
    InvoiceType Type,
    InvoiceStatus Status,
    DateTimeOffset IssueDate,
    string BookingNumber,
    string CustomerName,
    decimal Total,
    decimal Paid);

/// <summary>A renter's own invoice in "my bookings" (non-void only).</summary>
public sealed record MyInvoiceDto(int Id, int BookingId, string Number, InvoiceType Type, InvoiceStatus Status, DateTimeOffset IssueDate, decimal Total);
