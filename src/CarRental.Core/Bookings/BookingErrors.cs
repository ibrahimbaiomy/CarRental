namespace CarRental.Core.Bookings;

/// <summary>Booking error codes (localized as <c>Error.{Code}</c>).</summary>
public static class BookingErrors
{
    public const string InvalidTimeStep = "Bookings.InvalidTimeStep";
    public const string ReturnNotAfterPickup = "Bookings.ReturnNotAfterPickup";
    public const string PickupInPast = "Bookings.PickupInPast";
    public const string TooShort = "Bookings.TooShort";
    public const string TooSoon = "Bookings.TooSoon";
    public const string CarNotFound = "Bookings.CarNotFound";
    public const string CarNotBookable = "Bookings.CarNotBookable";
    public const string CarNotAvailable = "Bookings.CarNotAvailable";
    public const string CustomerNotFound = "Bookings.CustomerNotFound";
    public const string NoCustomerProfile = "Bookings.NoCustomerProfile";
    public const string DriverNotOffered = "Bookings.DriverNotOffered";
    public const string TooManyPending = "Bookings.TooManyPending";
}
