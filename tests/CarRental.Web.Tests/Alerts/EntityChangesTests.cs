using CarRental.Web.Components.Shared;
using CarRental.Web.Infrastructure.Alerts;

namespace CarRental.Web.Tests.Alerts;

/// <summary>D72 follow-up: popups opened from alerts tell the page behind them what kind of record changed.</summary>
public class EntityChangesTests
{
    [Fact]
    public async Task Every_open_page_hears_the_kind_that_changed()
    {
        var changes = new EntityChanges();
        var heard = new List<ChangedKinds>();
        changes.Changed += k => { heard.Add(k); return Task.CompletedTask; };
        changes.Changed += k => { heard.Add(k); return Task.CompletedTask; };

        await changes.RaiseAsync(ChangedKinds.Maintenance);

        Assert.Equal([ChangedKinds.Maintenance, ChangedKinds.Maintenance], heard);
    }

    [Fact]
    public async Task Nobody_listening_is_fine() => await new EntityChanges().RaiseAsync(ChangedKinds.Booking);

    [Fact]
    public void A_plate_in_plain_text_is_one_left_to_right_run_without_breakable_spaces()
    {
        var text = Bidi.PlateText("م ل ك 6290");
        Assert.Equal("⁦م ل ك 6290⁩", text);
        Assert.DoesNotContain(' ', text);
    }
}
