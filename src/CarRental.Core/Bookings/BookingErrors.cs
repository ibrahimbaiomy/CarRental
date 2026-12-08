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
    public const string InvalidTransition = "Bookings.InvalidTransition";
    public const string CustomerBlacklisted = "Bookings.CustomerBlacklisted";
    public const string LicenseIncomplete = "Bookings.LicenseIncomplete";
    public const string LicenseExpiresBeforeReturn = "Bookings.LicenseExpiresBeforeReturn";
    public const string UnderMinimumAge = "Bookings.UnderMinimumAge";
    public const string PickupPassed = "Bookings.PickupPassed";
    public const string ReasonRequired = "Bookings.ReasonRequired";
    public const string CancelAfterPickup = "Bookings.CancelAfterPickup";
    public const string NoShowTooEarly = "Bookings.NoShowTooEarly";
    public const string ExtendNotLater = "Bookings.ExtendNotLater";
    public const string ReturnInPast = "Bookings.ReturnInPast";
    public const string SameCar = "Bookings.SameCar";
    public const string DatesIncomplete = "Bookings.DatesIncomplete";
    public const string NoDeadline = "Bookings.NoDeadline";
    public const string DeadlinePassed = "Bookings.DeadlinePassed";
    public const string DeadlineNotLater = "Bookings.DeadlineNotLater";
    public const string DeadlineAfterPickup = "Bookings.DeadlineAfterPickup";
    public const string DeliveryNotOffered = "Bookings.DeliveryNotOffered";
    public const string AddressRequired = "Bookings.AddressRequired";
    public const string AddressNotEditable = "Bookings.AddressNotEditable";
    public const string AddressTooLong = "Bookings.AddressTooLong";
}
