using CarRental.Core.Common;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>The driver option for a renter and dates (D16, D26), for the booking forms.</summary>
public partial class BookingService
{
    /// <summary>
    /// Whether the driver is offered and whether it is forced for this customer and these company-local dates
    /// (<see cref="DriverRule"/>). Staff ask for <paramref name="customerId"/>; a renter always gets their own record.
    /// </summary>
    public async Task<Result<DriverOptionDto>> DriverOptionAsync(int? customerId, DateTime pickupLocal, DateTime returnLocal)
    {
        var staff = IsStaff;
        if (!staff && !_currentUser.IsInRole(AppRoles.Customer))
        {
            return Result<DriverOptionDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var customer = staff
            ? await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId)
            : await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.ApplicationUserId == _currentUser.UserId);
        if (customer is null)
        {
            return Result<DriverOptionDto>.Failure(staff ? BookingErrors.CustomerNotFound : BookingErrors.NoCustomerProfile);
        }

        var settings = await SettingsAsync(db);
        var reasons = DriverRule.LicenseErrors(customer, DateOnly.FromDateTime(pickupLocal), DateOnly.FromDateTime(returnLocal), settings.MinRenterAge);
        return new DriverOptionDto(settings.DriverEnabled, DriverRule.IsForced(settings.DriverEnabled, reasons), settings.DriverDailyFee, reasons);
    }
}
