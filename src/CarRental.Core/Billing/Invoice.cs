using CarRental.Core.Bookings;
using CarRental.Core.Common;

namespace CarRental.Core.Billing;

/// <summary>D39: a rental invoice per confirmation, or the invoice for a cancellation / no-show fee.</summary>
public enum InvoiceType
{
    Rental,
    CancellationFee,
}

/// <summary>Issued until paid; Void keeps the invoice for history (D8, D39).</summary>
public enum InvoiceStatus
{
    Issued,
    PartiallyPaid,
    Paid,
    Void,
}

/// <summary>Why an invoice was voided: by the system with a booking change, or by staff to correct it (D8).</summary>
public enum InvoiceVoidCause
{
    Cancellation,
    NoShow,
    Expiry,
    Reassign,
    Correction,
}

/// <summary>What a line bills. Labels are shown in the reader's language; only Extra lines carry text.</summary>
public enum InvoiceLineKind
{
    Rental,
    Driver,
    Extension,
    DriverExtension,
    LateFee,
    CancellationFee,
    Extra,

    /// <summary>D66: bringing the car to the renter at pickup (fixed fee, taxable).</summary>
    Delivery,

    /// <summary>D66: collecting the car from the renter at return (fixed fee, taxable).</summary>
    Collection,
}

/// <summary>
/// An invoice (D39). The customer and company details are copied at issue time (D11). Amounts never
/// include the security deposit (D40). Tax = the booking's saved <see cref="TaxPercent"/> × the sum of the
/// taxable lines, rounded once (D27), recalculated whenever a line is added. Final once the booking is
/// Completed; corrections are a void plus a new invoice (D8).
/// </summary>
public class Invoice : BaseEntity<int>
{
    /// <summary>"INV-2026-000123" (D29).</summary>
    public string Number { get; set; } = string.Empty;

    public InvoiceType Type { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Issued;

    public int BookingId { get; set; }

    public Booking? Booking { get; set; }

    public int CustomerId { get; set; }

    public DateTimeOffset IssueDate { get; set; }

    // ---- customer snapshot (D11) ----
    private string _customerName = string.Empty;

    public string CustomerName
    {
        get => _customerName;
        set
        {
            _customerName = value;
            SearchCustomerName = CarRental.Core.Common.ArabicSearch.Normalize(value);
        }
    }

    /// <summary>Search key of <see cref="CustomerName"/> (D68, <see cref="CarRental.Core.Common.ArabicSearch"/>), kept in step by the setter.</summary>
    public string SearchCustomerName { get; private set; } = string.Empty;

    public string? CustomerPhone { get; set; }

    public string? CustomerNationalId { get; set; }

    // ---- company snapshot (D11, D22) ----
    public string? CompanyNameAr { get; set; }

    public string? CompanyNameEn { get; set; }

    public string? CompanyPhone { get; set; }

    public string? CompanyEmail { get; set; }

    public string? CompanyAddress { get; set; }

    public string? TaxRegistrationNumber { get; set; }

    public string? CompanyLogoPath { get; set; }

    // ---- amounts ----
    /// <summary>The booking's saved tax rate (D11).</summary>
    public decimal TaxPercent { get; set; }

    public decimal Subtotal { get; set; }

    public decimal TaxAmount { get; set; }

    public decimal Total { get; set; }

    // ---- void ----
    public DateTimeOffset? VoidedAt { get; set; }

    public InvoiceVoidCause? VoidCause { get; set; }

    public string? VoidReason { get; set; }

    public List<InvoiceLine> Lines { get; set; } = [];
}

/// <summary>One invoice line; Amount = Quantity × UnitPrice. Soft deleted like every child table (D8).</summary>
public class InvoiceLine : BaseEntity<int>
{
    public int InvoiceId { get; set; }

    public Invoice? Invoice { get; set; }

    public InvoiceLineKind Kind { get; set; }

    /// <summary>Staff text for Extra lines; other kinds are labelled from resources.</summary>
    public string? Description { get; set; }

    public int Quantity { get; set; } = 1;

    public decimal UnitPrice { get; set; }

    public decimal Amount { get; set; }

    public bool IsTaxable { get; set; } = true;

    public int SortOrder { get; set; }
}
