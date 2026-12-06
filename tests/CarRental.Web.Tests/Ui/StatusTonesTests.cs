using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Fleet;
using CarRental.Core.Incidents;
using CarRental.Core.Notifications;
using CarRental.Web.Components.Shared;

namespace CarRental.Web.Tests.Ui;

/// <summary>UI guidelines §2: one status-colour map with every value placed; meanings that must not drift.</summary>
public class StatusTonesTests
{
    [Fact]
    public void Every_status_value_has_a_tone()
    {
        Assert.All(Enum.GetValues<BookingStatus>(), s => StatusTones.For(s));
        Assert.All(Enum.GetValues<CarStatus>(), s => StatusTones.For(s));
        Assert.All(Enum.GetValues<InvoiceStatus>(), s => StatusTones.For(s));
        Assert.All(Enum.GetValues<PaymentStatus>(), s => StatusTones.For(s));
        Assert.All(Enum.GetValues<IncidentStatus>(), s => StatusTones.For(s));
        Assert.All(Enum.GetValues<IncidentSeverity>(), s => StatusTones.For(s));
        Assert.All(Enum.GetValues<NotificationStatus>(), s => StatusTones.For(s));
    }

    [Fact]
    public void The_car_with_the_customer_has_the_same_tone_everywhere()
    {
        Assert.Equal(StatusTone.Accent, StatusTones.For(BookingStatus.PickedUp));
        Assert.Equal(StatusTone.Accent, StatusTones.For(CarStatus.Rented));
        Assert.Equal(StatusTones.For(BookingStatus.Confirmed), StatusTones.For(CarStatus.Booked));
    }

    [Fact]
    public void Every_tone_has_whole_badge_classes()
    {
        foreach (var tone in Enum.GetValues<StatusTone>())
        {
            Assert.StartsWith("badge-", StatusTones.BadgeClass(tone));
            Assert.StartsWith("badge-", StatusTones.BadgeClass(tone, outline: true));
        }

        Assert.Equal("badge-soft badge-warning", StatusTones.BadgeClass(StatusTone.Warning));
        Assert.Equal("badge-outline badge-error", StatusTones.BadgeClass(StatusTone.Error, outline: true));
    }
}
