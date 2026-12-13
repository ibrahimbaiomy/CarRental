using CarRental.Core.Settings;

namespace CarRental.Core.Bookings;

public sealed record PriceQuote(int RentalDays, decimal Subtotal, decimal TaxAmount, decimal TotalAmount);

public sealed record CancellationCharge(decimal Fee, decimal Tax)
{
    public decimal Total => Fee + Tax;
}

/// <summary>Pricing rules (D25, D16, D39). Pure: no database, no clock.</summary>
public static class BookingPricing
{
    private const int MinutesPerDay = 24 * 60;

    /// <summary>
    /// Rental days (D25): 24-hour blocks between pickup and return measured on company-local wall-clock
    /// time (D52), so 10:00 to 10:00 next day is one day even across a DST change. Time beyond the last
    /// whole block adds a day only when it exceeds <paramref name="graceMinutes"/>. At least 1 day.
    /// </summary>
    public static int RentalDays(DateTime pickupLocal, DateTime returnLocal, int graceMinutes)
    {
        var minutes = (long)Math.Ceiling((returnLocal - pickupLocal).TotalMinutes);
        if (minutes <= 0)
        {
            return 1;
        }

        var days = minutes / MinutesPerDay;
        var remainder = minutes % MinutesPerDay;
        if (remainder > graceMinutes)
        {
            days++;
        }

        return (int)Math.Max(1, days);
    }

    /// <summary>
    /// Rental length in hours on company-local wall-clock time, for <c>MinRentalHours</c> (D42, D52):
    /// 10:00 to 10:00 next day is 24 hours on both DST nights. Late-fee hours use real elapsed time (D25).
    /// </summary>
    public static double WallClockHours(DateTime pickupLocal, DateTime returnLocal) =>
        (returnLocal - pickupLocal).TotalHours;

    /// <summary>
    /// Subtotal = days × (daily price + driver fee when chosen) + the delivery and collection fees
    /// (<paramref name="tripFees"/>, D66); tax on the subtotal (D16, D39).
    /// </summary>
    public static PriceQuote Quote(int rentalDays, decimal dailyPrice, bool withDriver, decimal driverDailyFee, decimal taxPercent,
        decimal tripFees = 0m)
    {
        var perDay = dailyPrice + (withDriver ? driverDailyFee : 0m);
        var subtotal = rentalDays * perDay + tripFees;
        var tax = Round(subtotal * taxPercent / 100m);
        return new PriceQuote(rentalDays, subtotal, tax, subtotal + tax);
    }

    /// <summary>
    /// Cancellation or no-show fee (D24) from the booking's saved policy (D11): fixed value or percent of
    /// the subtotal without the delivery and collection fees (<paramref name="tripFees"/>, D66), capped at that
    /// amount; tax with the saved rate when the saved policy says taxable.
    /// </summary>
    public static CancellationCharge CancellationFee(
        CancellationFeeMode mode, decimal value, decimal subtotal, bool taxable, decimal taxPercent, decimal tripFees = 0m)
    {
        var rental = Math.Max(0m, subtotal - tripFees);
        var fee = mode == CancellationFeeMode.Percent ? Round(rental * value / 100m) : Round(value);
        fee = Math.Clamp(fee, 0m, rental);
        var tax = taxable ? Round(fee * taxPercent / 100m) : 0m;
        return new CancellationCharge(fee, tax);
    }

    /// <summary>
    /// Late return (D25), from the values saved on the booking (D11): nothing until
    /// <paramref name="returnDate"/> + <paramref name="graceMinutes"/>; after that the hours from the
    /// booked return to the actual return in real elapsed time (D52), rounded up, times
    /// <paramref name="feePerHour"/>, capped at one day's rate (<paramref name="dayRate"/> = daily price +
    /// driver fee) for each started 24 hours late. The fee is before tax.
    /// </summary>
    public static (int Hours, decimal Fee) LateFee(
        DateTimeOffset returnDate, DateTimeOffset actualReturn, int graceMinutes, decimal feePerHour, decimal dayRate)
    {
        if (actualReturn <= returnDate.AddMinutes(graceMinutes))
        {
            return (0, 0m);
        }

        var late = (actualReturn - returnDate).Ticks;
        var hours = (int)((late + TimeSpan.TicksPerHour - 1) / TimeSpan.TicksPerHour);
        var fullDays = hours / 24;
        var rest = hours % 24;
        var fee = (fullDays * Math.Min(24 * feePerHour, dayRate)) + Math.Min(rest * feePerHour, dayRate);
        return (hours, Round(fee));
    }

    /// <summary>Money rounding (D39): 2 decimals, halves away from zero.</summary>
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
