using CarRental.Core.Common.Validation;

namespace CarRental.Core.Billing;

public static class BillingErrors
{
    public const string ExtraDescriptionRequired = "Billing.ExtraDescriptionRequired";
    public const string ExtraAmountInvalid = "Billing.ExtraAmountInvalid";
    public const string TooManyExtras = "Billing.TooManyExtras";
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
