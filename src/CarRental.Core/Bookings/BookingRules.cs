using CarRental.Core.Common;

namespace CarRental.Core.Bookings;

/// <summary>Booking limits (D42). Pure: callers pass local and UTC times and the settings values.</summary>
public static class BookingRules
{
    public const int TimeStepMinutes = 30;

    /// <summary>Delivery and collection addresses (D66).</summary>
    public const int AddressMaxLength = 500;

    /// <param name="pickupLocal">Company-local wall-clock pickup as entered.</param>
    /// <param name="returnLocal">Company-local wall-clock return as entered.</param>
    /// <param name="pickupUtc">The pickup instant (already converted, D52).</param>
    /// <param name="online">True for renter bookings: the lead time applies; staff bookings are exempt.</param>
    public static List<Error> CheckLimits(
        DateTime pickupLocal,
        DateTime returnLocal,
        DateTimeOffset pickupUtc,
        DateTimeOffset nowUtc,
        int minRentalHours,
        int minLeadTimeMinutes,
        bool online)
    {
        var errors = new List<Error>();

        if (!IsOnStep(pickupLocal) || !IsOnStep(returnLocal))
        {
            errors.Add(new Error(BookingErrors.InvalidTimeStep));
        }

        if (returnLocal <= pickupLocal)
        {
            errors.Add(new Error(BookingErrors.ReturnNotAfterPickup, "ReturnLocal"));
            return errors;
        }

        if (pickupUtc < nowUtc)
        {
            errors.Add(new Error(BookingErrors.PickupInPast, "PickupLocal"));
        }
        else if (online && pickupUtc < nowUtc.AddMinutes(minLeadTimeMinutes))
        {
            errors.Add(new Error(BookingErrors.TooSoon, "PickupLocal"));
        }

        // D42: on local wall-clock time, like rental days (D52).
        if (BookingPricing.WallClockHours(pickupLocal, returnLocal) < minRentalHours)
        {
            errors.Add(new Error(BookingErrors.TooShort, "ReturnLocal"));
        }

        return errors;
    }

    public static bool IsOnStep(DateTime local) =>
        local.Minute % TimeStepMinutes == 0 && local.Second == 0 && local.Millisecond == 0;
}
