using CarRental.Core.Billing;
using CarRental.Core.Common;
using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Reports;

/// <summary>
/// Daily revenue on company-local days (D52), shared by the dashboard and the revenue report.
/// Invoiced = totals of the non-void invoices issued that day (D39; never the deposit, D40).
/// Collected = money paid toward invoices that day: Payment + DepositApplied − Refund, succeeded rows only,
/// never online money flagged NeedsRefund (D45), the same rule as <see cref="Payment.PaidEffect"/>.
/// </summary>
internal static class RevenueSeries
{
    /// <summary>One row per day from <paramref name="from"/> to <paramref name="to"/> inclusive (days without money are 0).</summary>
    public static async Task<IReadOnlyList<RevenueDayDto>> DailyAsync(AppDbContext db, IClock clock, DateOnly from, DateOnly to)
    {
        var start = clock.GetUtcRange(from).StartUtc;
        var end = clock.GetUtcRange(to).EndUtc;

        var invoices = await db.Invoices.AsNoTracking()
            .Where(i => i.Status != InvoiceStatus.Void && i.IssueDate >= start && i.IssueDate < end)
            .Select(i => new { i.IssueDate, i.Total })
            .ToListAsync();
        var payments = await Collected(db)
            .Where(p => p.PaidAt >= start && p.PaidAt < end)
            .Select(p => new { p.PaidAt, Amount = p.Kind == PaymentKind.Refund ? -p.Amount : p.Amount })
            .ToListAsync();

        var invoiced = invoices.GroupBy(i => LocalDay(clock, i.IssueDate)).ToDictionary(g => g.Key, g => g.Sum(i => i.Total));
        var collected = payments.GroupBy(p => LocalDay(clock, p.PaidAt)).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));

        var days = new List<RevenueDayDto>();
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            days.Add(new RevenueDayDto(day, invoiced.GetValueOrDefault(day), collected.GetValueOrDefault(day)));
        }

        return days;
    }

    /// <summary>Payment rows that count as collected money (see the class summary); a Refund row counts negative.</summary>
    public static IQueryable<Payment> Collected(AppDbContext db) => db.Payments.AsNoTracking()
        .Where(p => p.Status == PaymentStatus.Succeeded && !p.NeedsRefund
            && (p.Kind == PaymentKind.Payment || p.Kind == PaymentKind.DepositApplied || p.Kind == PaymentKind.Refund));

    public static DateOnly LocalDay(IClock clock, DateTimeOffset instant) => DateOnly.FromDateTime(clock.ToLocal(instant).DateTime);
}
