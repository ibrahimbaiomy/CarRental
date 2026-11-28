using CarRental.Core.Data;

namespace CarRental.Core.Incidents;

/// <summary>Incident numbers "INC-{company-local year}-{counter:000000}" from a sequence (D29).</summary>
public static class IncidentNumbers
{
    public const string SequenceName = "IncidentNumbers";

    public static async Task<string> NextAsync(AppDbContext db, int localYear, CancellationToken cancellationToken = default) =>
        Format(localYear, await SequenceNumbers.NextAsync(db, SequenceName, cancellationToken));

    public static string Format(int localYear, long counter) => SequenceNumbers.Format("INC", localYear, counter);
}
