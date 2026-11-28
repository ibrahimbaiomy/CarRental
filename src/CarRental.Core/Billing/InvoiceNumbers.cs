using CarRental.Core.Data;

namespace CarRental.Core.Billing;

/// <summary>Invoice numbers "INV-{company-local year}-{counter:000000}" from one sequence for both types (D29).</summary>
public static class InvoiceNumbers
{
    public const string SequenceName = "InvoiceNumbers";

    public static async Task<string> NextAsync(AppDbContext db, int localYear, CancellationToken cancellationToken = default) =>
        Format(localYear, await SequenceNumbers.NextAsync(db, SequenceName, cancellationToken));

    public static string Format(int localYear, long counter) => SequenceNumbers.Format("INV", localYear, counter);
}
