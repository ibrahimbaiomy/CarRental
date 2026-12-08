using CarRental.Core.Billing;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Billing;

// Starting an online payment (D23, D34, D45, D48, D51): a Pending Online row with a random reference and a
// gateway session for the amount still required. Bookings are 1000 + 14 % = 1140. Tests run one at a time.
public class OnlinePaymentStartTests : IClassFixture<BookingFixture>, IAsyncLifetime
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public OnlinePaymentStartTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    public Task InitializeAsync() => Timing(OnlinePaymentTiming.AfterConfirmation, OnlinePaymentAmount.Advance, 30m);

    public async Task DisposeAsync()
    {
        _data.ActAsStaff();
        await Timing(OnlinePaymentTiming.None, OnlinePaymentAmount.Total, 0m);
    }

    [Fact]
    public async Task After_confirmation_the_renter_pays_the_advance_through_a_session_that_ends_by_the_deadline()
    {
        var (customerId, userId) = await LicensedRenterAsync();
        var id = await ConfirmedAsync(customerId);
        var deadline = (await _data.LoadAsync(id)).ExpiresAt!.Value; // 24 h after confirmation

        _data.ActAsRenter(userId);
        var url = await Online().StartAsync(id);

        Assert.True(url.IsSuccess, string.Join(", ", url.Errors.Select(e => e.Code)));
        var session = _core.PaymentGateway.Sessions.Last();
        Assert.Equal($"https://gateway.test/checkout/{session.Reference:N}", url.Value);
        Assert.Equal((342m, "EGP", (await _data.LoadAsync(id)).Number), (session.Amount, session.Currency, session.Description)); // 30 % of 1140
        Assert.Equal(Now.AddMinutes(30), session.ExpiresAt); // PendingExpiryMinutes is sooner than the deadline
        Assert.True(session.ExpiresAt < deadline);

        await using var db = await _data.DbAsync();
        var row = await db.Payments.SingleAsync(p => p.GatewayReference == session.Reference);
        Assert.Equal((id, PaymentKind.Payment, PaymentMethod.Online, PaymentStatus.Pending, 342m), (row.BookingId, row.Kind, row.Method, row.Status, row.Amount));
        Assert.NotNull(row.InvoiceId);

        // A pending row pays nothing yet: the deadline stays and staff still see the whole balance.
        _data.ActAsStaff(AppRoles.Accountant);
        var money = (await Billing().GetBookingBillingAsync(id)).Value.Money;
        Assert.Equal((0m, 1140m), (money.NetPaid, money.BalanceDue));
        Assert.NotNull((await _data.LoadAsync(id)).ExpiresAt);
    }

    [Fact]
    public async Task Before_confirmation_a_pending_request_pays_the_total_and_the_session_ends_at_its_expiry()
    {
        await Timing(OnlinePaymentTiming.BeforeConfirmation, OnlinePaymentAmount.Total, 0m);
        try
        {
            var (_, userId) = await _data.RenterAsync(licensed: true); // an unlicensed renter would get a driver (D26)
            _data.ActAsRenter(userId);
            var created = await _data.Bookings().CreateAsync(new BookingRequestDto
            {
                CarId = await _data.CarAsync(1000m),
                PickupLocal = _data.LocalAt(3, 10),
                ReturnLocal = _data.LocalAt(4, 10),
            });
            Assert.True(created.IsSuccess, string.Join(", ", created.Errors.Select(e => e.Code)));

            _core.Time.Advance(TimeSpan.FromMinutes(10));
            Assert.True((await Online().StartAsync(created.Value.Id)).IsSuccess);

            var session = _core.PaymentGateway.Sessions.Last();
            Assert.Equal(1140m, session.Amount);
            Assert.Equal((await _data.LoadAsync(created.Value.Id)).ExpiresAt, session.ExpiresAt); // 20 minutes left, sooner than 30
        }
        finally
        {
            await Timing(OnlinePaymentTiming.AfterConfirmation, OnlinePaymentAmount.Advance, 30m);
        }
    }

    [Fact]
    public async Task Only_the_renter_on_their_own_booking_while_a_payment_is_awaited()
    {
        var (customerId, userId) = await LicensedRenterAsync();
        var id = await ConfirmedAsync(customerId);
        var other = await ConfirmedAsync(await _data.LicensedCustomerAsync());

        _data.ActAsStaff();
        Assert.Equal(CommonErrors.Forbidden, (await Online().StartAsync(id)).Errors.Single().Code);

        _data.ActAsRenter(userId);
        Assert.Equal(CommonErrors.NotFound, (await Online().StartAsync(other)).Errors.Single().Code);

        // Paid by staff in full: nothing left to pay online.
        _data.ActAsStaff(AppRoles.Accountant);
        Assert.True((await Billing().RecordPaymentAsync(id, new PaymentRecordDto { Amount = 1140m }, await _data.VersionAsync(id))).IsSuccess);
        _data.ActAsRenter(userId);
        Assert.Equal(BillingErrors.NothingDue, (await Online().StartAsync(id)).Errors.Single().Code);

        // Deadline passed: the booking no longer awaits a payment.
        var lapsed = await ConfirmedAsync(customerId);
        _core.Time.Advance(TimeSpan.FromHours(25));
        _data.ActAsRenter(userId);
        Assert.Equal(BillingErrors.NothingDue, (await Online().StartAsync(lapsed)).Errors.Single().Code);

        // No online payment in the settings, or no gateway configured.
        var open = await ConfirmedAsync(customerId);
        _data.ActAsRenter(userId);
        await using (var scope = _core.CreateScope())
        {
            var noGateway = ActivatorUtilities.CreateInstance<OnlinePaymentService>(scope.ServiceProvider, Enumerable.Empty<IPaymentGateway>());
            Assert.False(noGateway.IsAvailable);
            Assert.Equal(BillingErrors.OnlinePaymentUnavailable, (await noGateway.StartAsync(open)).Errors.Single().Code);
        }

        await Timing(OnlinePaymentTiming.None, OnlinePaymentAmount.Advance, 30m);
        _data.ActAsRenter(userId);
        Assert.Equal(BillingErrors.OnlinePaymentUnavailable, (await Online().StartAsync(open)).Errors.Single().Code);
        await Timing(OnlinePaymentTiming.AfterConfirmation, OnlinePaymentAmount.Advance, 30m);
    }

    [Fact]
    public async Task Settings_refuse_online_payment_timing_without_a_gateway()
    {
        _data.ActAsStaff(AppRoles.Admin);
        await using var scope = _core.CreateScope();
        var withGateway = scope.ServiceProvider.GetRequiredService<SettingsService>();
        var noGateway = ActivatorUtilities.CreateInstance<SettingsService>(scope.ServiceProvider, Enumerable.Empty<IPaymentGateway>());
        var dto = (await withGateway.GetAsync()).Value;

        dto.OnlinePaymentTiming = OnlinePaymentTiming.BeforeConfirmation;
        var refused = await noGateway.SaveAsync(dto);
        Assert.Equal((SettingsErrors.NoPaymentGateway, "OnlinePaymentTiming"), (refused.Errors.Single().Code, refused.Errors.Single().Field));

        dto.OnlinePaymentTiming = OnlinePaymentTiming.AfterConfirmation;
        var saved = await withGateway.SaveAsync(dto);
        Assert.True(saved.IsSuccess);

        saved.Value.OnlinePaymentTiming = OnlinePaymentTiming.None;
        Assert.True((await noGateway.SaveAsync(saved.Value)).IsSuccess);
        await Timing(OnlinePaymentTiming.AfterConfirmation, OnlinePaymentAmount.Advance, 30m);
    }

    // ---------- helpers ----------

    private OnlinePaymentService Online() => _core.CreateScope().ServiceProvider.GetRequiredService<OnlinePaymentService>();

    private BillingService Billing() => _core.CreateScope().ServiceProvider.GetRequiredService<BillingService>();

    private Task Timing(OnlinePaymentTiming timing, OnlinePaymentAmount amount, decimal advance) => _data.UpdateSettingsAsync(s =>
    {
        s.OnlinePaymentTiming = timing;
        s.OnlinePaymentAmount = amount;
        s.AdvancePercent = advance;
        s.ConfirmedPaymentDueHours = 24;
        s.PendingExpiryMinutes = 30;
    });

    private async Task<(int CustomerId, int UserId)> LicensedRenterAsync()
    {
        var renter = await _data.RenterAsync();
        await using var db = await _data.DbAsync();
        var c = await db.Customers.SingleAsync(x => x.Id == renter.CustomerId);
        c.NationalId = "29001019" + Random.Shared.Next(100_000, 999_999);
        c.LicenseNumber = "LR-" + Random.Shared.Next(100_000, 999_999);
        c.LicenseExpiry = _data.Clock.Today.AddYears(3);
        c.DateOfBirth = new DateOnly(1990, 1, 1);
        await db.SaveChangesAsync();
        return renter;
    }

    private async Task<int> ConfirmedAsync(int customerId)
    {
        _data.ActAsStaff();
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
}
