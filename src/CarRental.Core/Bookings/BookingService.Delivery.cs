using CarRental.Core.Common;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Bookings;

/// <summary>Which trip address (D66).</summary>
public enum BookingAddressKind
{
    Delivery,
    Collection,
}

public partial class BookingService
{
    /// <summary>
    /// Staff change a trip address (D66): the delivery address until pickup (Pending or Confirmed), the
    /// collection address until return (also PickedUp). The choice and its fee stay as saved (D11).
    /// <paramref name="rowVersion"/> is the version the staff member saw.
    /// </summary>
    public async Task<Result> UpdateAddressAsync(int bookingId, BookingAddressKind kind, string? address, byte[] rowVersion)
    {
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (!IsStaff)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        var error = AddressError(address);
        if (error is not null)
        {
            return Result.Failure(error, "Address");
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (IsStale(booking, rowVersion))
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        var beforePickup = booking.Status is BookingStatus.Pending or BookingStatus.Confirmed;
        if (kind == BookingAddressKind.Delivery)
        {
            if (!booking.WithDelivery || !beforePickup)
            {
                return Result.Failure(BookingErrors.AddressNotEditable);
            }

            booking.DeliveryAddress = address!.Trim();
        }
        else
        {
            if (!booking.WithCollection || !(beforePickup || booking.Status == BookingStatus.PickedUp))
            {
                return Result.Failure(BookingErrors.AddressNotEditable);
            }

            booking.CollectionAddress = address!.Trim();
        }

        db.Entry(booking).Property(b => b.RowVersion).OriginalValue = rowVersion;
        return await SaveAsync(db, transaction: null);
    }

    /// <summary>Null when the address can be saved (D66): not blank, within <see cref="BookingRules.AddressMaxLength"/>.</summary>
    internal static string? AddressError(string? address) =>
        string.IsNullOrWhiteSpace(address) ? BookingErrors.AddressRequired
        : address.Trim().Length > BookingRules.AddressMaxLength ? BookingErrors.AddressTooLong
        : null;
}
