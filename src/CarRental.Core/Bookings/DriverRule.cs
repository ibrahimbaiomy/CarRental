using CarRental.Core.Common;
using CarRental.Core.Customers;

namespace CarRental.Core.Bookings;

/// <summary>
/// The renter's licence rules for a rental (D16) and the forced driver (D26). The licence blocks renting when its
/// data is incomplete, it expires before the return day, or the renter is under the minimum age on the pickup day.
/// With the driver service on, such a renter gets a driver: the booking is made with driver, and a booking with
/// driver skips the licence and age rules at confirm and pickup. With the service off the rules block as before.
/// </summary>
public static class DriverRule
{
    /// <summary>What blocks this customer from driving the car themselves for these company-local days (all at once).</summary>
    public static List<Error> LicenseErrors(Customer customer, DateOnly pickupDay, DateOnly returnDay, int minimumAge)
    {
        ArgumentNullException.ThrowIfNull(customer);

        var errors = new List<Error>();
        var license = CustomerLicense.Status(customer.NationalId, customer.LicenseNumber, customer.LicenseExpiry, customer.DateOfBirth,
            pickupDay, minimumAge);
        if (!license.IsComplete)
        {
            errors.Add(new Error(BookingErrors.LicenseIncomplete));
            return errors;
        }

        if (customer.LicenseExpiry < returnDay)
        {
            errors.Add(new Error(BookingErrors.LicenseExpiresBeforeReturn));
        }

        if (CustomerLicense.AgeOn(customer.DateOfBirth!.Value, pickupDay) < minimumAge)
        {
            errors.Add(new Error(BookingErrors.UnderMinimumAge));
        }

        return errors;
    }

    /// <summary>The driver is forced when the service is on and the licence would block the rental.</summary>
    public static bool IsForced(bool driverEnabled, IReadOnlyCollection<Error> licenseErrors) => driverEnabled && licenseErrors.Count > 0;
}

/// <summary>
/// The driver option for a renter and dates (D26): offered when the service is on; forced (checked and locked) when
/// the licence would block the rental, with the reasons; otherwise free to choose, unchecked by default.
/// </summary>
public sealed record DriverOptionDto(bool Offered, bool Forced, decimal DailyFee, IReadOnlyList<Error> Reasons);
