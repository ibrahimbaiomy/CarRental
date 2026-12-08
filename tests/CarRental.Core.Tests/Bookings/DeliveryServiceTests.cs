using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Bookings;

/// <summary>
/// D66: delivery at pickup and collection at return, a fixed fee per trip from the settings, copied to the booking
/// (D11), taxable, invoiced as their own lines, left out of percentage cancellation fees; staff may change the
/// addresses (delivery until pickup, collection until return); the booking emails show them.
/// </summary>
public class DeliveryServiceTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;

    public DeliveryServiceTests(BookingFixture fixture)
    {
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private Task EnableAsync(bool enabled = true) => _data.UpdateSettingsAsync(s =>
    {
        s.DeliveryEnabled = enabled;
        s.DeliveryFee = 150m;
        s.CollectionFee = 100m;
    });

    private BookingRequestDto Request(int car, int customer, bool delivery = true, bool collection = true, bool confirmNow = false, int pickupDay = 3) => new()
    {
        CarId = car,
        CustomerId = customer,
        PickupLocal = _data.LocalAt(pickupDay, 10),
        ReturnLocal = _data.LocalAt(pickupDay + 1, 10),
        WithDelivery = delivery,
        DeliveryAddress = delivery ? "  12 Nile St, Zamalek  " : null,
        WithCollection = collection,
        CollectionAddress = collection ? "5 Tahrir Sq" : null,
        ConfirmNow = confirmNow,
    };

    [Fact]
    public async Task Fees_are_saved_taxed_and_invoiced_as_their_own_lines()
    {
        await EnableAsync();
        var car = await _data.CarAsync(1000m);
        var customer = await _data.LicensedCustomerAsync();

        var quote = (await _data.Bookings().QuoteAsync(car, _data.LocalAt(3, 10), _data.LocalAt(4, 10), false, true, true)).Value;
        var created = await _data.Bookings().CreateAsync(Request(car, customer, confirmNow: true));

        Assert.True(created.IsSuccess, string.Join(", ", created.Errors.Select(e => e.Code)));
        Assert.Equal((150m, 100m, 1250m, 1425m), (quote.DeliveryFee, quote.CollectionFee, quote.Subtotal, quote.TotalAmount));
        var b = await _data.LoadAsync(created.Value.Id);
        Assert.Equal(("12 Nile St, Zamalek", "5 Tahrir Sq"), (b.DeliveryAddress, b.CollectionAddress));
        Assert.Equal((150m, 100m, 1250m, 175m, 1425m), (b.DeliveryFee, b.CollectionFee, b.Subtotal, b.TaxAmount, b.TotalAmount));

        await using var db = await _data.DbAsync();
        var invoice = await db.Invoices.Include(i => i.Lines).SingleAsync(i => i.BookingId == b.Id);
        Assert.Equal([InvoiceLineKind.Rental, InvoiceLineKind.Delivery, InvoiceLineKind.Collection], invoice.Lines.Select(l => l.Kind).Order());
        Assert.All(invoice.Lines, l => Assert.True(l.IsTaxable));
        Assert.Equal(1425m, invoice.Total);
    }

    [Fact]
    public async Task The_saved_fees_stay_when_the_settings_change_and_extension_adds_only_days()
    {
        await EnableAsync();
        var car = await _data.CarAsync(1000m);
        var created = await _data.Bookings().CreateAsync(Request(car, await _data.LicensedCustomerAsync(), collection: false, confirmNow: true));
        await _data.UpdateSettingsAsync(s => s.DeliveryFee = 999m);

        var id = created.Value.Id;
        var extended = await _data.Bookings().ExtendAsync(id, _data.LocalAt(5, 10), await _data.VersionAsync(id));

        Assert.True(extended.IsSuccess, string.Join(", ", extended.Errors.Select(e => e.Code)));
        var b = await _data.LoadAsync(id);
        Assert.Equal((150m, 0m, 2150m), (b.DeliveryFee, b.CollectionFee, b.Subtotal)); // 2 days + one delivery
        await EnableAsync();
    }

    [Fact]
    public async Task Percentage_cancellation_fees_leave_the_trip_fees_out()
    {
        await EnableAsync();
        var car = await _data.CarAsync(1000m);
        var created = await _data.Bookings().CreateAsync(Request(car, await _data.LicensedCustomerAsync(), confirmNow: true, pickupDay: 1));

        var preview = (await _data.Bookings().PreviewCancellationAsync(created.Value.Id)).Value;

        Assert.False(preview.IsFree);
        Assert.Equal((100m, 14m), (preview.Fee, preview.Tax)); // 10% of the 1000 rental, not of 1250
        Assert.Equal(100m, BookingPricing.CancellationFee(CarRental.Core.Settings.CancellationFeeMode.Percent, 10m, 1250m, false, 0m, 250m).Fee);
    }

    [Fact]
    public async Task Choices_need_the_service_on_and_an_address()
    {
        var car = await _data.CarAsync(1000m);
        var customer = await _data.LicensedCustomerAsync();
        await EnableAsync(false);
        try
        {
            var off = await _data.Bookings().CreateAsync(Request(car, customer));
            Assert.Equal(BookingErrors.DeliveryNotOffered, off.Errors.Single().Code);
            Assert.Equal(BookingErrors.DeliveryNotOffered, (await _data.Bookings().QuoteAsync(car, _data.LocalAt(3, 10), _data.LocalAt(4, 10), false, true)).Errors.Single().Code);
        }
        finally
        {
            await EnableAsync();
        }

        var request = Request(car, customer);
        request.DeliveryAddress = " ";
        request.CollectionAddress = new string('x', BookingRules.AddressMaxLength + 1);
        var missing = await _data.Bookings().CreateAsync(request);

        Assert.Equal(
            [(BookingErrors.AddressRequired, "DeliveryAddress"), (BookingErrors.AddressTooLong, "CollectionAddress")],
            missing.Errors.Select(e => (e.Code, e.Field)));
    }

    [Fact]
    public async Task Staff_change_the_delivery_address_until_pickup_and_the_collection_address_until_return()
    {
        await EnableAsync();
        var car = await _data.CarAsync(1000m);
        var id = (await _data.Bookings().CreateAsync(Request(car, await _data.LicensedCustomerAsync()))).Value.Id;

        var delivery = await _data.Bookings().UpdateAddressAsync(id, BookingAddressKind.Delivery, " 7 Corniche ", await _data.VersionAsync(id));
        var stale = await _data.Bookings().UpdateAddressAsync(id, BookingAddressKind.Collection, "x", new byte[8]);
        var blank = await _data.Bookings().UpdateAddressAsync(id, BookingAddressKind.Collection, "", await _data.VersionAsync(id));

        Assert.True(delivery.IsSuccess);
        Assert.Equal(CommonErrors.ConcurrencyConflict, stale.Errors.Single().Code);
        Assert.Equal(BookingErrors.AddressRequired, blank.Errors.Single().Code);
        Assert.Equal("7 Corniche", (await _data.LoadAsync(id)).DeliveryAddress);

        await using (var db = await _data.DbAsync())
        {
            (await db.Bookings.SingleAsync(b => b.Id == id)).Status = BookingStatus.PickedUp;
            await db.SaveChangesAsync();
        }

        Assert.Equal(BookingErrors.AddressNotEditable,
            (await _data.Bookings().UpdateAddressAsync(id, BookingAddressKind.Delivery, "8 Corniche", await _data.VersionAsync(id))).Errors.Single().Code);
        Assert.True((await _data.Bookings().UpdateAddressAsync(id, BookingAddressKind.Collection, "9 Corniche", await _data.VersionAsync(id))).IsSuccess);
        var details = (await _data.Bookings().GetAsync(id)).Value;
        Assert.Equal(("9 Corniche", false, true), (details.CollectionAddress, details.Actions.EditDeliveryAddress, details.Actions.EditCollectionAddress));

        _data.ActAsRenter((await _data.RenterAsync()).UserId);
        try
        {
            Assert.Equal(CommonErrors.Forbidden,
                (await _data.Bookings().UpdateAddressAsync(id, BookingAddressKind.Collection, "x", await _data.VersionAsync(id))).Errors.Single().Code);
        }
        finally
        {
            _data.ActAsStaff();
        }
    }

    [Fact]
    public async Task The_new_booking_email_shows_the_chosen_trips_only()
    {
        await EnableAsync();
        await _data.SetOpsEmailsAsync("ops@test.local");
        var car = await _data.CarAsync(1000m);
        var customer = await _data.LicensedCustomerAsync();
        var withDelivery = (await _data.Bookings().CreateAsync(Request(car, customer, collection: false))).Value.Id;
        var plain = (await _data.Bookings().CreateAsync(Request(car, customer, delivery: false, collection: false, pickupDay: 6))).Value.Id;

        await using var db = await _data.DbAsync();
        string Body(int id) => db.Notifications.Single(n => n.RelatedEntityId == id && n.TemplateKey == NotificationTemplateKeys.BookingCreated).Body;

        Assert.Contains("12 Nile St, Zamalek", Body(withDelivery));
        Assert.DoesNotContain("5 Tahrir Sq", Body(withDelivery));
        Assert.DoesNotContain("<p style=\"margin:0 0 14px 0;\"></p>", Body(plain));
        await _data.SetOpsEmailsAsync(null);
    }
}
