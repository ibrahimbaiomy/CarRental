using CarRental.Core.Alerts;
using CarRental.Web.Infrastructure.Alerts;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarRental.Web.Tests.Alerts;

/// <summary>D72: the in-process hub sends each alert to its own user's open screens only.</summary>
public class StaffAlertHubTests
{
    [Fact]
    public void An_alert_reaches_every_screen_of_its_user_and_nobody_else()
    {
        var hub = new StaffAlertHub(NullLogger<StaffAlertHub>.Instance);
        var firstTab = new List<StaffAlertSignal>();
        var secondTab = new List<StaffAlertSignal>();
        var other = new List<StaffAlertSignal>();
        using var a1 = hub.Subscribe(1, s => Record(firstTab, s));
        using var a2 = hub.Subscribe(1, s => Record(secondTab, s));
        using var b = hub.Subscribe(2, s => Record(other, s));

        hub.Posted([new StaffAlertPosted(1, 10), new StaffAlertPosted(2, 20), new StaffAlertPosted(1, 11)]);

        Assert.Equal([10L, 11L], Assert.Single(firstTab).NewAlertIds);
        Assert.Equal([10L, 11L], Assert.Single(secondTab).NewAlertIds);
        Assert.Equal([20L], Assert.Single(other).NewAlertIds);

        // A read in one tab: the user's screens refresh their count; nothing new.
        hub.ReadChanged(2);
        Assert.Empty(other[1].NewAlertIds);
        Assert.Single(firstTab);
    }

    [Fact]
    public void A_closed_screen_gets_nothing_and_a_failing_one_does_not_stop_the_others()
    {
        var hub = new StaffAlertHub(NullLogger<StaffAlertHub>.Instance);
        var closed = new List<StaffAlertSignal>();
        var open = new List<StaffAlertSignal>();
        var subscription = hub.Subscribe(7, s => Record(closed, s));
        using var failing = hub.Subscribe(7, _ => throw new InvalidOperationException("circuit gone"));
        using var working = hub.Subscribe(7, s => Record(open, s));
        subscription.Dispose();
        subscription.Dispose(); // twice is harmless

        hub.Posted([new StaffAlertPosted(7, 1)]);

        Assert.Empty(closed);
        Assert.Single(open);
        Assert.Equal(2, hub.SubscriberCount(7));
    }

    [Fact]
    public void Nobody_listening_is_fine()
    {
        var hub = new StaffAlertHub(NullLogger<StaffAlertHub>.Instance);
        hub.Posted([new StaffAlertPosted(3, 1)]);
        hub.ReadChanged(3);
        Assert.Equal(0, hub.SubscriberCount(3));
    }

    private static Task Record(List<StaffAlertSignal> list, StaffAlertSignal signal)
    {
        list.Add(signal);
        return Task.CompletedTask;
    }
}
