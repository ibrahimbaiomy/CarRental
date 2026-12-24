using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Notifications;
using CarRental.Core.Settings;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Bookings;

// One database per class; tests run one at a time and restore any setting they change.
public class BookingLifecycleTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public BookingLifecycleTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff();
    }

    private DateTimeOffset Now => _core.Time.GetUtcNow();

    // ---------- confirm ----------

    [Fact]
    public async Task Staff_confirm_sets_confirmed_at_and_emails_the_renter()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync(email: Email());
        var created = await _data.Bookings().CreateAsync(Request(car, customer, _data.LocalAt(3, 10), _data.LocalAt(5, 10)));
        Assert.True(created.IsSuccess);

        var confirmed = await Confirm(created.Value.Id);

        Assert.True(confirmed.IsSuccess, Codes(confirmed));
        var b = await _data.LoadAsync(created.Value.Id);
        Assert.Equal(BookingStatus.Confirmed, b.Status);
        Assert.Equal(Now, b.ConfirmedAt);
        Assert.Null(b.ExpiresAt); // OnlinePaymentTiming None: no payment deadline
        Assert.True(await HasEmailAsync(b.Id, NotificationTemplateKeys.BookingConfirmed));
    }

    [Fact]
    public async Task Confirm_reports_every_customer_rule_at_once()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync(change: c =>
        {
            c.IsBlacklisted = true;
            c.LicenseExpiry = _data.Clock.Today.AddDays(1);
            c.DateOfBirth = _data.Clock.Today.AddYears(-18);
        });
        var id = await PendingAsync(car, customer, days: 5);

        var result = await Confirm(id);

        Assert.Equal(
            new[] { BookingErrors.CustomerBlacklisted, BookingErrors.LicenseExpiresBeforeReturn, BookingErrors.UnderMinimumAge }.Order(),
            result.Errors.Select(e => e.Code).Order());
        Assert.Equal(BookingStatus.Pending, (await _data.LoadAsync(id)).Status);
    }

    [Fact]
    public async Task Confirm_needs_complete_license_data_staff_and_a_bookable_car()
    {
        var incomplete = await _data.CustomerAsync();
        var car = await _data.CarAsync();
        var id = await PendingAsync(car, incomplete, days: 5);
        Assert.Equal(BookingErrors.LicenseIncomplete, (await Confirm(id)).Errors.Single().Code);

        var outOfService = await _data.CarAsync();
        var id2 = await PendingAsync(outOfService, await _data.LicensedCustomerAsync(), days: 5);
        await using (var db = await _data.DbAsync())
        {
            (await db.Cars.SingleAsync(c => c.Id == outOfService)).Status = CarStatus.OutOfService;
            await db.SaveChangesAsync();
        }

        Assert.Equal(BookingErrors.CarNotBookable, (await Confirm(id2)).Errors.Single().Code);

        var (_, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);
        Assert.Equal(CommonErrors.Forbidden, (await Confirm(id2)).Errors.Single().Code);
    }

    [Fact]
    public async Task Confirm_refuses_when_another_booking_now_holds_the_car()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync();
        var start = Now.AddDays(6);
        var lapsed = await _data.RawBookingAsync(car, customer, start, start.AddDays(1), BookingStatus.Pending, expiresAt: Now.AddMinutes(-5));
        await _data.RawBookingAsync(car, customer, start.AddHours(2), start.AddDays(2), BookingStatus.Confirmed);

        Assert.Equal(BookingErrors.CarNotAvailable, (await Confirm(lapsed)).Errors.Single().Code);
    }

    [Fact]
    public async Task Payment_deadline_after_confirmation_unless_it_falls_after_pickup()
    {
        await _data.UpdateSettingsAsync(s =>
        {
            s.OnlinePaymentTiming = OnlinePaymentTiming.AfterConfirmation;
            s.ConfirmedPaymentDueHours = 24;
        });
        try
        {
            var customer = await _data.LicensedCustomerAsync();
            var far = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(3), Now.AddDays(4), BookingStatus.Pending);
            var near = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddHours(12), Now.AddDays(2), BookingStatus.Pending);

            Assert.True((await Confirm(far)).IsSuccess);
            Assert.True((await Confirm(near)).IsSuccess);

            Assert.Equal(Now.AddHours(24), (await _data.LoadAsync(far)).ExpiresAt);
            Assert.Null((await _data.LoadAsync(near)).ExpiresAt); // collected at pickup (D44)
        }
        finally
        {
            await _data.UpdateSettingsAsync(s => s.OnlinePaymentTiming = OnlinePaymentTiming.None);
        }
    }

    [Fact]
    public async Task Staff_can_confirm_an_expired_booking_while_pickup_is_still_ahead()
    {
        var customer = await _data.LicensedCustomerAsync();
        var ahead = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddMinutes(30), Now.AddDays(1), BookingStatus.Expired,
            change: b => b.ExpiredFromStatus = BookingStatus.Pending);
        var passed = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddMinutes(-30), Now.AddDays(1), BookingStatus.Expired,
            change: b => b.ExpiredFromStatus = BookingStatus.Pending);

        // 30 minutes ahead is inside the online lead time: staff are not bound by it (D34).
        Assert.True((await Confirm(ahead)).IsSuccess);
        var b = await _data.LoadAsync(ahead);
        Assert.Equal(BookingStatus.Confirmed, b.Status);
        Assert.Null(b.ExpiredFromStatus);

        Assert.Equal(BookingErrors.PickupPassed, (await Confirm(passed)).Errors.Single().Code);
    }

    [Fact]
    public async Task Only_pending_or_expired_bookings_can_be_confirmed()
    {
        var customer = await _data.LicensedCustomerAsync();
        foreach (var status in new[] { BookingStatus.Confirmed, BookingStatus.Cancelled, BookingStatus.Completed, BookingStatus.NoShow })
        {
            var id = await _data.RawBookingAsync(await _data.CarAsync(), customer, Now.AddDays(3), Now.AddDays(4), status);
            Assert.Equal(BookingErrors.InvalidTransition, (await Confirm(id)).Errors.Single().Code);
        }
    }

    [Fact]
    public async Task Re_confirming_an_expired_booking_and_a_new_booking_for_the_same_car_let_exactly_one_win()
    {
        for (var round = 0; round < 5; round++)
        {
            var car = await _data.CarAsync();
            var customer = await _data.LicensedCustomerAsync();
            var expired = await _data.RawBookingAsync(car, customer, _data.Utc(_data.LocalAt(5, 10)), _data.Utc(_data.LocalAt(6, 10)),
                BookingStatus.Expired, change: b => b.ExpiredFromStatus = BookingStatus.Pending);

            // The expired booking no longer holds the car, so the new request passes on its own;
            // run both at once, each in its own scope and transaction (D31).
            var confirm = Task.Run(() => Confirm(expired));
            var create = Task.Run(async () => (Result)await _data.Bookings().CreateAsync(
                Request(car, customer, _data.LocalAt(5, 14), _data.LocalAt(6, 14))));
            var results = await Task.WhenAll(confirm, create);

            Assert.Single(results, r => r.IsSuccess);
            Assert.Equal(BookingErrors.CarNotAvailable, results.Single(r => r.IsFailure).Errors.Single().Code);
            await using var db = await _data.DbAsync();
            Assert.Equal(1, await db.Bookings.CountAsync(b => b.CarId == car && (b.Status == BookingStatus.Confirmed || b.Status == BookingStatus.Pending)));
        }
    }

    // ---------- outdated version (the popup shows a booking that changed meanwhile) ----------

    [Fact]
    public async Task Confirm_refuses_an_outdated_version_including_a_booking_reassigned_since_it_was_loaded()
    {
        var customer = await _data.LicensedCustomerAsync();
        var from = await _data.CarAsync();
        var id = await PendingAsync(from, customer, days: 5);
        var seen = await _data.VersionAsync(id);

        // Another staff member moves it to another car, which then gets a clashing booking.
        var to = await _data.CarAsync();
        Assert.True((await _data.Bookings().ReassignAsync(id, to, false, seen)).IsSuccess);
        await _data.RawBookingAsync(to, customer, Now.AddDays(5).AddHours(2), Now.AddDays(7), BookingStatus.Confirmed);

        Assert.Equal(CommonErrors.ConcurrencyConflict, (await _data.Bookings().ConfirmAsync(id, seen)).Errors.Single().Code);
        var b = await _data.LoadAsync(id);
        Assert.Equal((BookingStatus.Pending, to, (DateTimeOffset?)null), (b.Status, b.CarId, b.ConfirmedAt));
    }

    [Fact]
    public async Task Cancel_refuses_an_outdated_version_so_the_shown_fee_is_the_one_applied()
    {
        var customer = await _data.LicensedCustomerAsync();
        var id = await ConfirmedAsync(customer, pickup: Now.AddHours(24));
        var seen = await _data.VersionAsync(id);

        // Changed meanwhile (as an extension would): the subtotal, and so the fee, differ from the preview.
        await using (var db = await _data.DbAsync())
        {
            var booking = await db.Bookings.SingleAsync(b => b.Id == id);
            booking.Subtotal = 2000m;
            await db.SaveChangesAsync();
        }

        Assert.Equal(CommonErrors.ConcurrencyConflict, (await _data.Bookings().CancelAsync(id, "Changed plans", seen)).Errors.Single().Code);
        var b = await _data.LoadAsync(id);
        Assert.Equal((BookingStatus.Confirmed, (decimal?)null), (b.Status, b.CancellationFeeAmount));
    }

    [Fact]
    public async Task Renter_cancel_checks_the_version_only_after_ownership()
    {
        var other = await _data.LicensedCustomerAsync();
        var foreign = await PendingAsync(await _data.CarAsync(), other, days: 3);
        var (customerId, userId) = await _data.RenterAsync();
        var own = await PendingAsync(await _data.CarAsync(), customerId, days: 3);
        var seen = await _data.VersionAsync(own);

        await using (var db = await _data.DbAsync()) // staff edited a note meanwhile
        {
            (await db.Bookings.SingleAsync(b => b.Id == own)).Notes = "Called the renter";
            await db.SaveChangesAsync();
        }

        _data.ActAsRenter(userId);
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await _data.Bookings().CancelAsync(own, null, seen)).Errors.Single().Code);
        // Someone else's booking is "not found" whatever version is sent (no probing, D14).
        Assert.Equal(CommonErrors.NotFound, (await _data.Bookings().CancelAsync(foreign, null, [])).Errors.Single().Code);
        Assert.Equal(BookingStatus.Pending, (await _data.LoadAsync(own)).Status);
    }

    [Fact]
    public async Task No_show_refuses_an_outdated_version()
    {
        var customer = await _data.LicensedCustomerAsync();
        var id = await ConfirmedAsync(customer, pickup: Now.AddHours(-2));
        var seen = await _data.VersionAsync(id);
        Assert.True((await Cancel(id, "Called after pickup time")).IsSuccess); // someone else acted first

        Assert.Equal(CommonErrors.ConcurrencyConflict, (await _data.Bookings().MarkNoShowAsync(id, "Did not come", seen)).Errors.Single().Code);
        var b = await _data.LoadAsync(id);
        Assert.Equal((BookingStatus.Cancelled, "Called after pickup time"), (b.Status, b.CancellationReason));
    }

    // ---------- confirm now on staff create ----------

    [Fact]
    public async Task Confirm_now_creates_a_confirmed_booking_and_emails_the_renter()
    {
        var car = await _data.CarAsync();
        var customer = await _data.LicensedCustomerAsync(email: Email());
        var request = Request(car, customer, _data.LocalAt(3, 10), _data.LocalAt(4, 10));
        request.ConfirmNow = true;

        var created = await _data.Bookings().CreateAsync(request);

        Assert.True(created.IsSuccess, Codes(created));
        var b = await _data.LoadAsync(created.Value.Id);
        Assert.Equal(BookingStatus.Confirmed, b.Status);
        Assert.Equal(Now, b.ConfirmedAt);
        Assert.True(await HasEmailAsync(b.Id, NotificationTemplateKeys.BookingConfirmed));
    }

    [Fact]
    public async Task Confirm_now_creates_nothing_when_a_confirm_rule_fails()
    {
        var car = await _data.CarAsync();
        var blacklisted = await _data.LicensedCustomerAsync(change: c => c.IsBlacklisted = true);
        var request = Request(car, blacklisted, _data.LocalAt(3, 10), _data.LocalAt(4, 10));
        request.ConfirmNow = true;

        var created = await _data.Bookings().CreateAsync(request);

        Assert.Equal(BookingErrors.CustomerBlacklisted, created.Errors.Single().Code);
        await using var db = await _data.DbAsync();
        Assert.False(await db.Bookings.AnyAsync(b => b.CarId == car));
    }

    [Fact]
    public async Task Confirm_now_is_ignored_for_renters()
    {
        var (_, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);
        var request = Request(await _data.CarAsync(), 0, _data.LocalAt(4, 10), _data.LocalAt(5, 10));
        request.ConfirmNow = true;

        var created = await _data.Bookings().CreateAsync(request);

        Assert.True(created.IsSuccess, Codes(created));
        Assert.Equal(BookingStatus.Pending, (await _data.LoadAsync(created.Value.Id)).Status);
    }

    // ---------- cancel ----------

    [Fact]
    public async Task Pending_cancels_free_and_staff_must_give_a_reason()
    {
        var id = await PendingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), days: 1);

        Assert.Equal(BookingErrors.ReasonRequired, (await Cancel(id, "  ")).Errors.Single().Code);
        Assert.True((await Cancel(id, "Customer called")).IsSuccess);

        var b = await _data.LoadAsync(id);
        Assert.Equal(BookingStatus.Cancelled, b.Status);
        Assert.Equal(Now, b.CancelledAt);
        Assert.Equal("Customer called", b.CancellationReason);
        Assert.Equal(0m, b.CancellationFeeAmount);
        Assert.Equal(0m, b.CancellationFeeTax);
    }

    [Fact]
    public async Task Confirmed_is_free_inside_the_window_and_charged_from_the_saved_policy_after_it()
    {
        var customer = await _data.LicensedCustomerAsync(email: Email());
        var early = await ConfirmedAsync(customer, pickup: Now.AddHours(49));
        var late = await ConfirmedAsync(customer, pickup: Now.AddHours(24));

        var preview = (await _data.Bookings().PreviewCancellationAsync(late)).Value;
        Assert.False(preview.IsFree);
        Assert.Equal((100m, 14m, 114m), (preview.Fee, preview.Tax, preview.Total)); // 10% of 1000 + 14% tax
        Assert.True((await _data.Bookings().PreviewCancellationAsync(early)).Value.IsFree);

        Assert.True((await Cancel(early, "Changed plans")).IsSuccess);
        Assert.True((await Cancel(late, "Changed plans")).IsSuccess);

        Assert.Equal(0m, (await _data.LoadAsync(early)).CancellationFeeAmount);
        var b = await _data.LoadAsync(late);
        Assert.Equal(100m, b.CancellationFeeAmount);
        Assert.Equal(14m, b.CancellationFeeTax);
        Assert.True(await HasEmailAsync(late, NotificationTemplateKeys.BookingCancelled));
    }

    [Fact]
    public async Task Renter_cancels_own_booking_before_pickup_only_and_never_someone_elses()
    {
        var (customerId, userId) = await _data.RenterAsync();
        var other = await _data.LicensedCustomerAsync();
        var own = await PendingAsync(await _data.CarAsync(), customerId, days: 3);
        var started = await ConfirmedAsync(customerId, pickup: Now.AddHours(-1));
        var foreign = await PendingAsync(await _data.CarAsync(), other, days: 3);

        _data.ActAsRenter(userId);
        Assert.True((await Cancel(own, reason: null)).IsSuccess); // no reason needed
        Assert.Equal(BookingErrors.CancelAfterPickup, (await Cancel(started, null)).Errors.Single().Code);
        Assert.Equal(CommonErrors.NotFound, (await Cancel(foreign, null)).Errors.Single().Code);
        Assert.Equal(CommonErrors.NotFound, (await _data.Bookings().PreviewCancellationAsync(foreign)).Errors.Single().Code);
        Assert.Equal(BookingErrors.InvalidTransition, (await Cancel(own, null)).Errors.Single().Code);
    }

    // ---------- no-show ----------

    [Fact]
    public async Task No_show_after_pickup_plus_grace_charges_without_a_free_window()
    {
        var customer = await _data.LicensedCustomerAsync();
        var tooEarly = await ConfirmedAsync(customer, pickup: Now.AddMinutes(-30)); // grace is 60 minutes
        var due = await ConfirmedAsync(customer, pickup: Now.AddHours(-2));
        var pending = await PendingAsync(await _data.CarAsync(), customer, days: 1);

        var preview = (await _data.Bookings().PreviewNoShowAsync(due)).Value;
        Assert.Equal((100m, 14m, 114m), (preview.Fee, preview.Tax, preview.Total));
        Assert.Equal(BookingErrors.NoShowTooEarly, (await NoShow(tooEarly, null)).Errors.Single().Code);
        Assert.Equal(BookingErrors.InvalidTransition, (await NoShow(pending, null)).Errors.Single().Code);
        Assert.True((await NoShow(due, "Did not come")).IsSuccess);

        var b = await _data.LoadAsync(due);
        Assert.Equal(BookingStatus.NoShow, b.Status);
        Assert.Equal(100m, b.CancellationFeeAmount);
        Assert.Equal(14m, b.CancellationFeeTax);

        var (_, userId) = await _data.RenterAsync();
        _data.ActAsRenter(userId);
        Assert.Equal(CommonErrors.Forbidden, (await NoShow(tooEarly, null)).Errors.Single().Code);
    }

    // ---------- expiry and payment ----------

    [Fact]
    public async Task Expiry_job_marks_due_bookings_with_their_previous_status_and_emails_the_renter()
    {
        var customer = await _data.LicensedCustomerAsync(email: Email());
        var start = Now.AddDays(4);
        var duePending = await _data.RawBookingAsync(await _data.CarAsync(), customer, start, start.AddDays(1), BookingStatus.Pending, Now.AddMinutes(-1));
        var dueConfirmed = await _data.RawBookingAsync(await _data.CarAsync(), customer, start, start.AddDays(1), BookingStatus.Confirmed, Now.AddMinutes(-1));
        var notYet = await _data.RawBookingAsync(await _data.CarAsync(), customer, start, start.AddDays(1), BookingStatus.Pending, Now.AddMinutes(10));
        var noDeadline = await _data.RawBookingAsync(await _data.CarAsync(), customer, start, start.AddDays(1), BookingStatus.Pending);

        Assert.True(await _data.Bookings().ExpireDueAsync() >= 2);

        var p = await _data.LoadAsync(duePending);
        Assert.Equal((BookingStatus.Expired, BookingStatus.Pending), (p.Status, p.ExpiredFromStatus));
        var c = await _data.LoadAsync(dueConfirmed);
        Assert.Equal((BookingStatus.Expired, BookingStatus.Confirmed), (c.Status, c.ExpiredFromStatus));
        Assert.Equal(BookingStatus.Pending, (await _data.LoadAsync(notYet)).Status);
        Assert.Equal(BookingStatus.Pending, (await _data.LoadAsync(noDeadline)).Status);
        Assert.True(await HasEmailAsync(duePending, NotificationTemplateKeys.BookingExpired));
        Assert.Equal(0, await _data.Bookings().ExpireDueAsync()); // nothing left
    }

    [Fact]
    public async Task Overlapping_expiry_runs_expire_and_email_each_booking_once()
    {
        // Several deadlines passed while the app was stopped, and two processes catch up at the same time (D73).
        var customer = await _data.LicensedCustomerAsync(email: Email());
        var start = Now.AddDays(4);
        var ids = new List<int>();
        for (var i = 0; i < 12; i++)
        {
            ids.Add(await _data.RawBookingAsync(await _data.CarAsync(), customer, start, start.AddDays(1),
                i % 2 == 0 ? BookingStatus.Pending : BookingStatus.Confirmed, Now.AddHours(-10 + (i * 0.5))));
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => _data.Bookings().ExpireDueAsync())));
        await _data.Bookings().ExpireDueAsync(); // whatever a run skipped

        foreach (var id in ids)
        {
            Assert.Equal(BookingStatus.Expired, (await _data.LoadAsync(id)).Status);
            Assert.Equal(1, await EmailCountAsync(id, NotificationTemplateKeys.BookingExpired));
        }
    }

    [Fact]
    public async Task Required_payment_clears_the_deadline_and_tells_operations_about_a_paid_pending_booking()
    {
        await _data.SetOpsEmailsAsync("ops1@test.local, ops2@test.local");
        try
        {
            var id = await _data.RawBookingAsync(await _data.CarAsync(), await _data.LicensedCustomerAsync(), Now.AddDays(3), Now.AddDays(4),
                BookingStatus.Pending, expiresAt: Now.AddMinutes(20));

            await using (var db = await _data.DbAsync())
            {
                var booking = await db.Bookings.SingleAsync(b => b.Id == id);
                await _data.Bookings().OnRequiredPaymentReceivedAsync(db, booking);
                await db.SaveChangesAsync();
            }

            Assert.Null((await _data.LoadAsync(id)).ExpiresAt);
            Assert.Equal(2, await EmailCountAsync(id, NotificationTemplateKeys.BookingPaidAwaitingConfirmation));
        }
        finally
        {
            await _data.SetOpsEmailsAsync(null);
        }
    }

    [Fact]
    public async Task New_booking_emails_every_operations_address_in_the_company_language()
    {
        await _data.SetOpsEmailsAsync("ops1@test.local,ops2@test.local");
        try
        {
            var created = await _data.Bookings().CreateAsync(Request(await _data.CarAsync(), await _data.CustomerAsync(), _data.LocalAt(3, 10), _data.LocalAt(4, 10)));
            Assert.True(created.IsSuccess);

            await using var db = await _data.DbAsync();
            var rows = await db.Notifications.Where(n => n.RelatedEntityId == created.Value.Id && n.TemplateKey == NotificationTemplateKeys.BookingCreated).ToListAsync();
            Assert.Equal(["ops1@test.local", "ops2@test.local"], rows.Select(r => r.Recipient).Order());
            Assert.All(rows, r => Assert.Contains(created.Value.Number, r.Subject));
            Assert.All(rows, r => Assert.Contains($"href=\"{TestAccountLinkBuilder.BaseUrl}admin/bookings\"", r.Body)); // "Open bookings" button
        }
        finally
        {
            await _data.SetOpsEmailsAsync(null);
        }
    }

    // ---------- helpers ----------

    // Actions as the booking popup sends them: with the version it loaded.
    private async Task<Result> Confirm(int id) => await _data.Bookings().ConfirmAsync(id, await _data.VersionAsync(id));

    private async Task<Result> Cancel(int id, string? reason) => await _data.Bookings().CancelAsync(id, reason, await _data.VersionAsync(id));

    private async Task<Result> NoShow(int id, string? reason) => await _data.Bookings().MarkNoShowAsync(id, reason, await _data.VersionAsync(id));

    private async Task<int> PendingAsync(int carId, int customerId, int days) =>
        await _data.RawBookingAsync(carId, customerId, Now.AddDays(days), Now.AddDays(days + 1), BookingStatus.Pending);

    /// <summary>A Confirmed booking with a 1000 subtotal and the fixture's saved policy (10%, 48 h, taxable at 14%).</summary>
    private async Task<int> ConfirmedAsync(int customerId, DateTimeOffset pickup) =>
        await _data.RawBookingAsync(await _data.CarAsync(), customerId, pickup, pickup.AddDays(1), BookingStatus.Confirmed, change: b =>
        {
            b.Subtotal = 1000m;
            b.TaxPercent = 14m;
            b.TaxAmount = 140m;
            b.TotalAmount = 1140m;
            b.CancellationFeeMode = CancellationFeeMode.Percent;
            b.CancellationFeeValue = 10m;
            b.FreeCancellationHours = 48;
            b.CancellationFeeTaxable = true;
            b.ConfirmedAt = Now.AddDays(-1);
        });

    private async Task<bool> HasEmailAsync(int bookingId, string templateKey) => await EmailCountAsync(bookingId, templateKey) > 0;

    private async Task<int> EmailCountAsync(int bookingId, string templateKey)
    {
        await using var db = await _data.DbAsync();
        return await db.Notifications.CountAsync(n =>
            n.RelatedEntityType == nameof(Booking) && n.RelatedEntityId == bookingId && n.TemplateKey == templateKey);
    }

    private static string Email() => $"c.{Guid.NewGuid():N}@test.local";

    private static string Codes(Result result) => string.Join(",", result.Errors.Select(e => e.Code));

    private static BookingRequestDto Request(int carId, int customerId, DateTime pickup, DateTime ret) => new()
    {
        CarId = carId,
        CustomerId = customerId,
        PickupLocal = pickup,
        ReturnLocal = ret,
    };
}
