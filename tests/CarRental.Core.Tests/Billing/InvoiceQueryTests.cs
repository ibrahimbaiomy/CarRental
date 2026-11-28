using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Billing;

// Invoice view, staff list and the renter's own invoices (D14, D39). Tax 14 %; tests run one at a time.
public class InvoiceQueryTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public InvoiceQueryTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    [Fact]
    public async Task The_invoice_view_has_the_snapshots_lines_and_what_was_paid_on_it()
    {
        var id = await ConfirmedAsync(await _data.LicensedCustomerAsync());
        var invoiceId = await CurrentInvoiceIdAsync(id);
        await Billing().RecordPaymentAsync(id, new PaymentRecordDto { Amount = 400m }, await _data.VersionAsync(id));

        var invoice = (await Billing().GetInvoiceAsync(invoiceId)).Value;

        Assert.Equal((InvoiceType.Rental, "Licensed Renter", "Toyota Corolla 2024"), (invoice.Type, invoice.CustomerName, invoice.CarName));
        Assert.Equal((await _data.LoadAsync(id)).Number, invoice.BookingNumber);
        Assert.Equal((InvoiceLineKind.Rental, 1, 1000m), (invoice.Lines.Single().Kind, invoice.Lines.Single().Quantity, invoice.Lines.Single().UnitPrice));
        Assert.Equal((1140m, 400m, 740m), (invoice.Total, invoice.Paid, invoice.Balance));
        Assert.Equal((PaymentKind.Payment, 400m), (invoice.Payments.Single().Kind, invoice.Payments.Single().Amount));
        Assert.False(invoice.CanCorrect); // Reception

        _data.ActAsStaff(AppRoles.Accountant);
        Assert.True((await Billing().GetInvoiceAsync(invoiceId)).Value.CanCorrect);
        _data.ActAsStaff();
        Assert.Equal(CommonErrors.NotFound, (await Billing().GetInvoiceAsync(int.MaxValue)).Errors.Single().Code);
    }

    [Fact]
    public async Task The_staff_list_filters_by_number_status_and_type()
    {
        var id = await ConfirmedAsync(await _data.LicensedCustomerAsync());
        var number = (await Billing().GetInvoiceAsync(await CurrentInvoiceIdAsync(id))).Value.Number;
        var bookingNumber = (await _data.LoadAsync(id)).Number;

        var byNumber = (await Billing().ListInvoicesAsync(new InvoiceFilterDto { Search = number })).Value;
        Assert.Equal(number, byNumber.Items.Single().Number);
        Assert.Equal(bookingNumber, (await Billing().ListInvoicesAsync(new InvoiceFilterDto { Search = bookingNumber })).Value.Items.Single().BookingNumber);
        Assert.Empty((await Billing().ListInvoicesAsync(new InvoiceFilterDto { Search = number, Status = InvoiceStatus.Paid })).Value.Items);
        Assert.Empty((await Billing().ListInvoicesAsync(new InvoiceFilterDto { Search = number, Type = InvoiceType.CancellationFee })).Value.Items);

        await Billing().RecordPaymentAsync(id, new PaymentRecordDto { Amount = 1140m }, await _data.VersionAsync(id));
        var paid = (await Billing().ListInvoicesAsync(new InvoiceFilterDto { Search = number, Status = InvoiceStatus.Paid })).Value.Items.Single();
        Assert.Equal(1140m, paid.Paid);

        var today = _data.Clock.Today;
        Assert.Single((await Billing().ListInvoicesAsync(new InvoiceFilterDto { Search = number, IssuedFrom = today, IssuedTo = today })).Value.Items);
        Assert.Empty((await Billing().ListInvoicesAsync(new InvoiceFilterDto { Search = number, IssuedFrom = today.AddDays(1) })).Value.Items);

        _data.ActAsRenter(1);
        Assert.Equal(CommonErrors.Forbidden, (await Billing().ListInvoicesAsync(new InvoiceFilterDto())).Errors.Single().Code);
        _data.ActAsStaff();
    }

    [Fact]
    public async Task A_renter_sees_only_their_own_non_void_invoices()
    {
        var (customerId, userId) = await _data.RenterAsync();
        await using (var db = await _data.DbAsync())
        {
            var c = await db.Customers.SingleAsync(x => x.Id == customerId);
            c.NationalId = "29001019" + Random.Shared.Next(100_000, 999_999);
            c.LicenseNumber = "LR-" + Random.Shared.Next(100_000, 999_999);
            c.LicenseExpiry = _data.Clock.Today.AddYears(3);
            c.DateOfBirth = new DateOnly(1990, 1, 1);
            await db.SaveChangesAsync();
        }

        var mine = await ConfirmedAsync(customerId);
        var theirs = await ConfirmedAsync(await _data.LicensedCustomerAsync());
        var reassigned = await ConfirmedAsync(customerId);
        Assert.True((await _data.Bookings().ReassignAsync(reassigned, await _data.CarAsync(1200m), true, await _data.VersionAsync(reassigned))).IsSuccess);
        var mineInvoice = await CurrentInvoiceIdAsync(mine);
        var theirInvoice = await CurrentInvoiceIdAsync(theirs);
        int voidedInvoice;
        await using (var db = await _data.DbAsync())
        {
            voidedInvoice = await db.Invoices.Where(i => i.BookingId == reassigned && i.Status == InvoiceStatus.Void).Select(i => i.Id).SingleAsync();
        }

        _data.ActAsRenter(userId);
        try
        {
            var list = (await Billing().MyInvoicesAsync()).Value;
            Assert.Equal(new[] { mine, reassigned }.Order(), list.Select(i => i.BookingId).Order());
            Assert.All(list, i => Assert.NotEqual(InvoiceStatus.Void, i.Status));
            Assert.DoesNotContain(list, i => i.Id == theirInvoice || i.Id == voidedInvoice);

            var own = (await Billing().GetMyInvoiceAsync(mineInvoice)).Value;
            Assert.False(own.CanCorrect);
            Assert.Equal(CommonErrors.NotFound, (await Billing().GetMyInvoiceAsync(theirInvoice)).Errors.Single().Code);
            Assert.Equal(CommonErrors.NotFound, (await Billing().GetMyInvoiceAsync(voidedInvoice)).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Billing().GetInvoiceAsync(mineInvoice)).Errors.Single().Code); // staff view
        }
        finally
        {
            _data.ActAsStaff();
        }
    }

    // ---------- helpers ----------

    private BillingService Billing() => _core.CreateScope().ServiceProvider.GetRequiredService<BillingService>();

    private async Task<int> ConfirmedAsync(int customerId)
    {
        var result = await _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = await _data.CarAsync(1000m),
            CustomerId = customerId,
            PickupLocal = _data.LocalAt(3, 10),
            ReturnLocal = _data.LocalAt(4, 10),
            ConfirmNow = true,
        });
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Code)));
        return result.Value.Id;
    }

    private async Task<int> CurrentInvoiceIdAsync(int bookingId)
    {
        await using var db = await _data.DbAsync();
        return await db.Invoices.Where(i => i.BookingId == bookingId && i.Status != InvoiceStatus.Void).Select(i => i.Id).SingleAsync();
    }
}
