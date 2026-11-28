using CarRental.Core.Attachments;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Incidents;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Attachments;
using CarRental.Core.Tests.Bookings;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Incidents;

// Shares one database with the other tests of the class; each test uses its own cars.
public class IncidentTests : IClassFixture<BookingFixture>
{
    private readonly BookingTestData _data;
    private readonly CoreServicesFixture _core;

    public IncidentTests(BookingFixture fixture)
    {
        _core = fixture.Core;
        _data = fixture.Data;
        _data.ActAsStaff(AppRoles.Operations);
    }

    [Fact]
    public async Task Create_numbers_the_incident_and_validates_the_form()
    {
        var car = await _data.CarAsync();
        var created = await Service().SaveAsync(Form(car));
        Assert.True(created.IsSuccess, Codes(created));

        var incident = await LoadAsync(created.Value);
        Assert.Matches($"^INC-{_data.Clock.Today.Year}-\\d{{6}}$", incident.Number);
        Assert.Equal(IncidentStatus.Open, incident.Status);
        Assert.Equal(_data.Utc(_data.LocalAt(-1, 14, 30)), incident.OccurredAt);
        Assert.Equal("Rear bumper scratched", incident.Description);
        Assert.Null(incident.MaintenanceRecordId);

        var second = await Service().SaveAsync(Form(car));
        Assert.NotEqual(incident.Number, (await LoadAsync(second.Value)).Number);

        var future = Form(car);
        future.OccurredLocal = _data.Clock.ToLocal(_core.Time.GetUtcNow().AddMinutes(5)).DateTime;
        Assert.Equal(IncidentErrors.OccurredInFuture, (await Service().SaveAsync(future)).Errors.Single().Code);

        var empty = Form(car);
        empty.Description = "   ";
        Assert.Equal(IncidentErrors.DescriptionRequired, (await Service().SaveAsync(empty)).Errors.Single().Code);

        Assert.Equal(IncidentErrors.CarNotFound, (await Service().SaveAsync(Form(await _data.CarAsync(isActive: false)))).Errors.Single().Code);
        Assert.Equal(IncidentErrors.CarNotFound, (await Service().SaveAsync(Form(0))).Errors.Single().Code);
    }

    [Fact]
    public async Task Linked_booking_must_be_a_started_rental_of_the_same_car_and_is_suggested_by_time()
    {
        var car = await _data.CarAsync();
        var other = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        var now = _core.Time.GetUtcNow();
        var rented = await _data.RawBookingAsync(car, customer, now.AddDays(-2), now.AddDays(1), BookingStatus.PickedUp);
        var done = await _data.RawBookingAsync(car, customer, now.AddDays(-10), now.AddDays(-8), BookingStatus.Completed);
        var pending = await _data.RawBookingAsync(car, customer, now.AddDays(5), now.AddDays(6), BookingStatus.Pending);
        var otherCar = await _data.RawBookingAsync(other, customer, now.AddDays(-2), now.AddDays(1), BookingStatus.PickedUp);

        var options = (await Service().BookingOptionsAsync(car)).Value;
        Assert.Equal(new[] { rented, done }, options.Select(o => o.Id));
        Assert.Equal(rented, Service().SuggestBooking(options, _data.Clock.ToLocal(now.AddHours(-3)).DateTime));
        Assert.Equal(done, Service().SuggestBooking(options, _data.Clock.ToLocal(now.AddDays(-9)).DateTime));
        Assert.Null(Service().SuggestBooking(options, _data.Clock.ToLocal(now.AddDays(-5)).DateTime));

        foreach (var wrong in new[] { pending, otherCar })
        {
            var form = Form(car);
            form.BookingId = wrong;
            Assert.Equal(IncidentErrors.BookingNotForCar, (await Service().SaveAsync(form)).Errors.Single().Code);
        }

        var linked = Form(car);
        linked.BookingId = rented;
        var id = (await Service().SaveAsync(linked)).Value;
        var forBooking = (await Service().ForBookingAsync(rented)).Value;
        Assert.Equal(id, forBooking.Single().Id);
        Assert.NotNull(forBooking.Single().BookingNumber);
        Assert.Empty((await Service().ForBookingAsync(done)).Value);
    }

    [Fact]
    public async Task Status_moves_forward_only_and_closed_is_final()
    {
        var car = await _data.CarAsync();
        var a = (await Service().SaveAsync(Form(car))).Value;
        Assert.True((await Service().SetStatusAsync(a, IncidentStatus.UnderReview, await VersionAsync(a))).IsSuccess);
        Assert.Equal(IncidentErrors.InvalidTransition, (await Service().SetStatusAsync(a, IncidentStatus.Open, await VersionAsync(a))).Errors.Single().Code);
        Assert.Equal(IncidentErrors.InvalidTransition, (await Service().SetStatusAsync(a, IncidentStatus.UnderReview, await VersionAsync(a))).Errors.Single().Code);

        // Under review it can still be edited.
        var edit = (await Service().GetAsync(a)).Value.Form;
        edit.EstimatedCost = 1500m;
        Assert.True((await Service().SaveAsync(edit)).IsSuccess);

        Assert.True((await Service().SetStatusAsync(a, IncidentStatus.Closed, await VersionAsync(a))).IsSuccess);
        var closed = await LoadAsync(a);
        Assert.Equal((IncidentStatus.Closed, _core.Time.GetUtcNow()), (closed.Status, closed.ClosedAt));
        Assert.Equal(IncidentErrors.Closed, (await Service().SetStatusAsync(a, IncidentStatus.UnderReview, closed.RowVersion)).Errors.Single().Code);
        var late = (await Service().GetAsync(a)).Value.Form;
        late.Description = "Changed after closing";
        Assert.Equal(IncidentErrors.Closed, (await Service().SaveAsync(late)).Errors.Single().Code);

        // Open → Closed directly.
        var b = (await Service().SaveAsync(Form(car))).Value;
        Assert.True((await Service().SetStatusAsync(b, IncidentStatus.Closed, await VersionAsync(b))).IsSuccess);
    }

    [Fact]
    public async Task Stale_versions_are_refused()
    {
        var car = await _data.CarAsync();
        var id = (await Service().SaveAsync(Form(car))).Value;
        var seen = await VersionAsync(id);
        var form = (await Service().GetAsync(id)).Value.Form;

        var other = (await Service().GetAsync(id)).Value.Form;
        other.Location = "Ring road";
        Assert.True((await Service().SaveAsync(other)).IsSuccess);

        form.Location = "Airport";
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Service().SaveAsync(form)).Errors.Single().Code);
        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Service().SetStatusAsync(id, IncidentStatus.Closed, seen)).Errors.Single().Code);
        Assert.Equal(("Ring road", IncidentStatus.Open), ((await LoadAsync(id)).Location, (await LoadAsync(id)).Status));
    }

    [Fact]
    public async Task Open_a_repair_record_blocks_the_car_emails_operations_and_happens_once()
    {
        await _data.SetOpsEmailsAsync("ops@test.local");
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        var held = await _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = car,
            CustomerId = customer,
            PickupLocal = _data.LocalAt(3, 10),
            ReturnLocal = _data.LocalAt(5, 10),
        });
        Assert.True(held.IsSuccess, Codes(held));

        var form = Form(car);
        form.Severity = IncidentSeverity.High;
        form.OpenRepair = true;
        var id = (await Service().SaveAsync(form)).Value;

        var incident = await LoadAsync(id);
        Assert.NotNull(incident.MaintenanceRecordId);
        await using (var db = await _data.DbAsync())
        {
            var record = await db.MaintenanceRecords.AsNoTracking().SingleAsync(m => m.Id == incident.MaintenanceRecordId);
            Assert.Equal((car, MaintenanceType.Repair, _core.Time.GetUtcNow(), (DateTimeOffset?)null),
                (record.CarId, record.Type, record.StartDate, record.EndDate));
            Assert.StartsWith(incident.Number, record.Notes);

            var email = await db.Notifications.AsNoTracking().SingleAsync(n => n.TemplateKey == NotificationTemplateKeys.MaintenanceOverlapsBookings
                && n.RelatedEntityType == nameof(MaintenanceRecord) && n.RelatedEntityId == record.Id);
            Assert.Equal("ops@test.local", email.Recipient);
            Assert.Contains(held.Value.Number, email.Body);
            Assert.Equal(CarStatus.Maintenance, (await db.Cars.AsNoTracking().SingleAsync(c => c.Id == car)).Status);
        }

        // The open record blocks new bookings.
        var blocked = await _data.Bookings().CreateAsync(new BookingRequestDto
        {
            CarId = car,
            CustomerId = customer,
            PickupLocal = _data.LocalAt(20, 10),
            ReturnLocal = _data.LocalAt(21, 10),
        });
        Assert.Equal(BookingErrors.CarNotAvailable, blocked.Errors.Single().Code);

        // An incident opens at most one record.
        var edit = (await Service().GetAsync(id)).Value;
        Assert.True(edit.HasRepairRecord);
        edit.Form.OpenRepair = true;
        Assert.True((await Service().SaveAsync(edit.Form)).IsSuccess);
        await using var after = await _data.DbAsync();
        Assert.Single(await after.MaintenanceRecords.Where(m => m.CarId == car).ToListAsync());
    }

    [Fact]
    public async Task Without_the_option_no_record_is_opened()
    {
        var car = await _data.CarAsync();
        var form = Form(car);
        form.Severity = IncidentSeverity.High;
        var id = (await Service().SaveAsync(form)).Value;

        Assert.Null((await LoadAsync(id)).MaintenanceRecordId);
        await using var db = await _data.DbAsync();
        Assert.False(await db.MaintenanceRecords.AnyAsync(m => m.CarId == car));
    }

    [Fact]
    public async Task Roles_follow_the_matrix()
    {
        var car = await _data.CarAsync();
        var id = (await Service().SaveAsync(Form(car))).Value;

        try
        {
            _data.ActAsStaff(AppRoles.Accountant);
            Assert.True((await Service().ListAsync(new IncidentFilterDto())).IsSuccess);
            Assert.True((await Service().GetAsync(id)).IsSuccess);
            Assert.Equal(CommonErrors.Forbidden, (await Service().SaveAsync(Form(car))).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().CarOptionsAsync()).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().UploadFileAsync(id, "a.png", Png())).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().SetStatusAsync(id, IncidentStatus.Closed, await VersionAsync(id))).Errors.Single().Code);

            // Reception reports and adds files while Open; no edit, status change or delete.
            _data.ActAsStaff(AppRoles.Reception);
            var reported = await Service().SaveAsync(Form(car));
            Assert.True(reported.IsSuccess, Codes(reported));
            Assert.True((await Service().UploadFileAsync(reported.Value, "a.png", Png())).IsSuccess);
            var edit = (await Service().GetAsync(reported.Value)).Value.Form;
            Assert.Equal(CommonErrors.Forbidden, (await Service().SaveAsync(edit)).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().SetStatusAsync(id, IncidentStatus.Closed, await VersionAsync(id))).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().DeleteAsync(reported.Value)).Errors.Single().Code);

            _data.ActAsStaff(AppRoles.Operations);
            Assert.True((await Service().SetStatusAsync(reported.Value, IncidentStatus.UnderReview, await VersionAsync(reported.Value))).IsSuccess);
            Assert.Equal(CommonErrors.Forbidden, (await Service().DeleteAsync(reported.Value)).Errors.Single().Code);
            Assert.True((await Service().UploadFileAsync(reported.Value, "b.png", Png())).IsSuccess);

            _data.ActAsStaff(AppRoles.Reception);
            Assert.Equal(CommonErrors.Forbidden, (await Service().UploadFileAsync(reported.Value, "c.png", Png())).Errors.Single().Code);

            _data.ActAsRenter(1);
            Assert.Equal(CommonErrors.Forbidden, (await Service().ListAsync(new IncidentFilterDto())).Errors.Single().Code);
            Assert.Equal(CommonErrors.Forbidden, (await Service().GetAsync(id)).Errors.Single().Code);
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Operations);
        }
    }

    [Fact]
    public async Task Admin_deletes_only_an_open_incident_with_its_files()
    {
        var car = await _data.CarAsync();
        var open = (await Service().SaveAsync(Form(car))).Value;
        var reviewed = (await Service().SaveAsync(Form(car))).Value;
        Assert.True((await Service().SetStatusAsync(reviewed, IncidentStatus.UnderReview, await VersionAsync(reviewed))).IsSuccess);
        var file = (await Service().UploadFileAsync(open, "police.pdf", new MemoryStream(UploadRulesTests.Pdf))).Value;
        Assert.Equal(CommonErrors.Forbidden, (await Service().DeleteFileAsync(open, file.Id)).Errors.Single().Code);

        _data.ActAsStaff(AppRoles.Admin);
        try
        {
            Assert.Equal(IncidentErrors.DeleteOnlyOpen, (await Service().DeleteAsync(reviewed)).Errors.Single().Code);
            Assert.True((await Service().DeleteAsync(open)).IsSuccess);

            await using var db = await _data.DbAsync();
            Assert.True((await db.Incidents.IgnoreQueryFilters().SingleAsync(i => i.Id == open)).IsDeleted);
            var attachment = await db.Attachments.IgnoreQueryFilters().SingleAsync(a => a.Id == file.Id);
            Assert.Equal((AttachmentEntityTypes.Incident, true), (attachment.EntityType, attachment.IsDeleted));
            Assert.False((await db.Incidents.SingleAsync(i => i.Id == reviewed)).IsDeleted);
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Operations);
        }
    }

    [Fact]
    public async Task Files_are_limited_and_only_admin_removes_one()
    {
        var car = await _data.CarAsync();
        var id = (await Service().SaveAsync(Form(car))).Value;
        var max = _core.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<UploadOptions>>().Value.MaxFilesPerIncident;
        for (var i = 0; i < max; i++)
        {
            Assert.True((await Service().UploadFileAsync(id, $"p{i}.png", Png())).IsSuccess);
        }

        Assert.Equal(IncidentErrors.TooManyFiles, (await Service().UploadFileAsync(id, "extra.png", Png())).Errors.Single().Code);
        Assert.Equal(UploadErrors.TypeNotAllowed, (await Service().UploadFileAsync(
            (await Service().SaveAsync(Form(car))).Value, "x.exe", new MemoryStream(UploadRulesTests.Exe))).Errors.Single().Code);

        var files = (await Service().GetAsync(id)).Value.Files;
        Assert.Equal(max, files.Count);
        _data.ActAsStaff(AppRoles.Admin);
        try
        {
            Assert.True((await Service().DeleteFileAsync(id, files[0].Id)).IsSuccess);
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Operations);
        }

        Assert.Equal(max - 1, (await Service().GetAsync(id)).Value.Files.Count);
    }

    [Fact]
    public async Task List_filters_and_car_delete_rule()
    {
        var car = await _data.CarAsync();
        var low = Form(car);
        low.Severity = IncidentSeverity.Low;
        low.Location = "Unique-Location-Alpha";
        var lowId = (await Service().SaveAsync(low)).Value;
        var high = Form(car);
        high.Severity = IncidentSeverity.High;
        high.Location = "Unique-Location-Alpha";
        var highId = (await Service().SaveAsync(high)).Value;
        Assert.True((await Service().SetStatusAsync(lowId, IncidentStatus.Closed, await VersionAsync(lowId))).IsSuccess);

        var all = (await Service().ListAsync(new IncidentFilterDto { Search = "Unique-Location-Alpha" })).Value.Items;
        Assert.Equal(new[] { highId, lowId }, all.Select(i => i.Id)); // not closed first
        Assert.Equal(new[] { highId }, (await Service().ListAsync(new IncidentFilterDto { Search = "Unique-Location-Alpha", Severity = IncidentSeverity.High })).Value.Items.Select(i => i.Id));
        Assert.Equal(new[] { lowId }, (await Service().ListAsync(new IncidentFilterDto { Search = "Unique-Location-Alpha", Status = IncidentStatus.Closed })).Value.Items.Select(i => i.Id));
        var number = (await LoadAsync(highId)).Number;
        Assert.Equal(new[] { highId }, (await Service().ListAsync(new IncidentFilterDto { Search = number })).Value.Items.Select(i => i.Id));

        _data.ActAsStaff(AppRoles.Admin);
        try
        {
            var fleet = _core.CreateScope().ServiceProvider.GetRequiredService<FleetService>();
            Assert.Equal(FleetErrors.CarHasIncidents, (await fleet.DeleteCarAsync(car)).Errors.Single().Code);
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Operations);
        }
    }

    [Fact]
    public async Task New_incident_emails_operations_once_with_encoded_values()
    {
        await _data.SetOpsEmailsAsync("ops1@test.local, ops2@test.local");
        var car = await _data.CarAsync();
        var customer = await _data.CustomerAsync();
        var now = _core.Time.GetUtcNow();
        var rented = await _data.RawBookingAsync(car, customer, now.AddDays(-2), now.AddDays(1), BookingStatus.PickedUp);
        string bookingNumber, plate;
        int reporter;
        await using (var db = await _data.DbAsync())
        {
            bookingNumber = await db.Bookings.Where(b => b.Id == rented).Select(b => b.Number).SingleAsync();
            plate = await db.Cars.Where(c => c.Id == car).Select(c => c.PlateNumber).SingleAsync();
            var user = new ApplicationUser { UserName = $"rec-{Guid.NewGuid():N}@test.local", FullName = "Mona <Reception>" };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            reporter = user.Id;
        }

        _core.CurrentUser.UserId = reporter;
        _core.CurrentUser.SetRoles(AppRoles.Reception);
        int id;
        try
        {
            var form = Form(car);
            form.BookingId = rented;
            form.Severity = IncidentSeverity.High;
            form.Location = "Gate <3>";
            form.Description = "<b>Glass</b> & mirror\nsecond line";
            id = (await Service().SaveAsync(form)).Value;
        }
        finally
        {
            _data.ActAsStaff(AppRoles.Operations);
        }

        var number = (await LoadAsync(id)).Number;
        var emails = await IncidentEmailsAsync(id);
        Assert.Equal(new[] { "ops1@test.local", "ops2@test.local" }, emails.Select(n => n.Recipient).Order());
        var email = emails[0];
        Assert.Equal("ar", email.Language); // the company's default language (D33)
        Assert.Contains(number, email.Subject);
        Assert.Contains(plate, email.Subject);
        Assert.Contains(bookingNumber, email.Body);
        Assert.Contains("عالية", email.Body);
        Assert.Contains("&lt;b&gt;Glass&lt;/b&gt; &amp; mirror", email.Body);
        Assert.DoesNotContain("<b>Glass", email.Body);
        Assert.Contains("Gate &lt;3&gt;", email.Body);
        Assert.Contains("Mona &lt;Reception&gt;", email.Body);
        Assert.Contains($"href=\"{TestAccountLinkBuilder.BaseUrl}admin/incidents\"", email.Body);

        // Edits and status changes send nothing more.
        var edit = (await Service().GetAsync(id)).Value.Form;
        edit.Location = "Gate 4";
        Assert.True((await Service().SaveAsync(edit)).IsSuccess);
        Assert.True((await Service().SetStatusAsync(id, IncidentStatus.UnderReview, await VersionAsync(id))).IsSuccess);
        Assert.Equal(2, (await IncidentEmailsAsync(id)).Count);

        // No recipients configured: the incident is saved without an email.
        await _data.SetOpsEmailsAsync(null);
        var quiet = (await Service().SaveAsync(Form(car))).Value;
        Assert.Empty(await IncidentEmailsAsync(quiet));
    }

    private async Task<List<Notification>> IncidentEmailsAsync(int incidentId)
    {
        await using var db = await _data.DbAsync();
        return await db.Notifications.AsNoTracking()
            .Where(n => n.TemplateKey == NotificationTemplateKeys.IncidentCreated
                && n.RelatedEntityType == nameof(Incident) && n.RelatedEntityId == incidentId)
            .ToListAsync();
    }

    private IncidentService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<IncidentService>();

    private IncidentEditDto Form(int carId) => new()
    {
        CarId = carId,
        OccurredLocal = _data.LocalAt(-1, 14, 30),
        Severity = IncidentSeverity.Medium,
        Description = "  Rear bumper scratched ",
    };

    private static MemoryStream Png() => new(UploadRulesTests.Png);

    private static string Codes(Result result) => string.Join(",", result.Errors.Select(e => e.Code));

    private async Task<Incident> LoadAsync(int id)
    {
        await using var db = await _data.DbAsync();
        return await db.Incidents.AsNoTracking().SingleAsync(i => i.Id == id);
    }

    private async Task<byte[]> VersionAsync(int id) => (await LoadAsync(id)).RowVersion;
}
