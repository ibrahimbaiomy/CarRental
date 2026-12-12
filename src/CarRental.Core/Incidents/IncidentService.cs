using CarRental.Core.Attachments;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Handovers;
using CarRental.Core.Maintenance;
using CarRental.Core.Notifications;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CarRental.Core.Incidents;

/// <summary>
/// Incident reports (D59; Instructions §5): every staff role views them; Admin, Operations and Reception
/// create them; Admin and Operations edit them and move their status (Open → UnderReview → Closed, or
/// Open → Closed; Closed is final). Only Admin deletes, and only an Open incident. Files: Admin and
/// Operations add them at any status, Reception while the incident is Open; only Admin removes one.
/// "Open a repair record" opens an open Repair maintenance record from now under the car lock and emails
/// operations the held bookings it overlaps, as damage at return does (D31, D56). A new incident is
/// emailed to operations in the same transaction (`Incident.Created`, D33).
/// </summary>
public class IncidentService
{
    private static readonly string[] CreateRoles = [AppRoles.Admin, AppRoles.Operations, AppRoles.Reception];
    private static readonly string[] ManageRoles = [AppRoles.Admin, AppRoles.Operations];

    /// <summary>The staff incidents page, linked from the new-incident email (D57).</summary>
    public const string OperationsPage = "admin/incidents";

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly AttachmentService _attachments;
    private readonly MaintenanceService _maintenance;
    private readonly CarStatusService _carStatus;
    private readonly NotificationOutbox _outbox;
    private readonly IAccountLinkBuilder _links;
    private readonly UploadOptions _uploadOptions;

    public IncidentService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        AttachmentService attachments,
        MaintenanceService maintenance,
        CarStatusService carStatus,
        NotificationOutbox outbox,
        IAccountLinkBuilder links,
        IOptions<UploadOptions> uploadOptions)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _attachments = attachments;
        _maintenance = maintenance;
        _carStatus = carStatus;
        _outbox = outbox;
        _links = links;
        _uploadOptions = uploadOptions.Value;
    }

    public bool CanView => AppRoles.Staff.Any(_currentUser.IsInRole);

    public bool CanCreate => CreateRoles.Any(_currentUser.IsInRole);

    public bool CanManage => ManageRoles.Any(_currentUser.IsInRole);

    public bool CanDelete => _currentUser.IsInRole(AppRoles.Admin);

    /// <summary>Admin and Operations edit an incident that is not Closed.</summary>
    public bool CanEdit(IncidentStatus status) => CanManage && status != IncidentStatus.Closed;

    /// <summary>Admin and Operations add files at any status; Reception while the incident is Open.</summary>
    public bool CanAddFiles(IncidentStatus status) =>
        CanManage || (_currentUser.IsInRole(AppRoles.Reception) && status == IncidentStatus.Open);

    public async Task<Result<PagedResult<IncidentListDto>>> ListAsync(IncidentFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!CanView)
        {
            return Result<PagedResult<IncidentListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var query = db.Incidents.AsNoTracking();
        if (filter.Status is IncidentStatus status)
        {
            query = query.Where(i => i.Status == status);
        }

        if (filter.Severity is IncidentSeverity severity)
        {
            query = query.Where(i => i.Severity == severity);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var plate = Car.NormalizePlate(term);
            var key = ArabicSearch.Normalize(term); // D68
            query = query.Where(i => i.Number.Contains(term)
                || i.Car!.NormalizedPlate.Contains(plate)
                || i.Car.SearchText.Contains(key)
                || i.SearchLocation.Contains(key));
        }

        return await ListSort.PageAsync(query, filter.Page, Projection);
    }

    /// <summary>Sortable columns of the incidents list (D69); newest created first by default (UI guidelines §5).</summary>
    public static SortMap<Incident> ListSort { get; } =
        new SortMap<Incident>(q => q.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id), q => q.ThenByDescending(i => i.Id))
            .Add("number", i => i.Number)
            .Add("car", i => i.Car!.Make + " " + i.Car.Model)
            .Add("occurred", i => i.OccurredAt)
            .Add("status", i => i.Status)
            .Add("booking", i => i.Booking != null ? i.Booking.Number : null);

    /// <summary>The incidents of one booking, for the booking details popup.</summary>
    public async Task<Result<IReadOnlyList<IncidentListDto>>> ForBookingAsync(int bookingId)
    {
        if (!CanView)
        {
            return Result<IReadOnlyList<IncidentListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        return await Project(db.Incidents.AsNoTracking()
                .Where(i => i.BookingId == bookingId)
                .OrderByDescending(i => i.OccurredAt).ThenByDescending(i => i.Id))
            .ToListAsync();
    }

    /// <summary>Active cars for the create form (retired cars are hidden everywhere, D32).</summary>
    public async Task<Result<IReadOnlyList<IncidentCarOptionDto>>> CarOptionsAsync()
    {
        if (!CanCreate)
        {
            return Result<IReadOnlyList<IncidentCarOptionDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        return await db.Cars.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Make).ThenBy(c => c.Model).ThenBy(c => c.PlateNumber)
            .Select(c => new IncidentCarOptionDto(c.Id, c.Make, c.Model, c.Year, c.PlateNumber))
            .ToListAsync();
    }

    /// <summary>The PickedUp and Completed bookings of a car, newest first, with their rental periods.</summary>
    public async Task<Result<IReadOnlyList<IncidentBookingOptionDto>>> BookingOptionsAsync(int carId)
    {
        if (!CanView)
        {
            return Result<IReadOnlyList<IncidentBookingOptionDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var now = _clock.UtcNow;
        var rows = await db.Bookings.AsNoTracking()
            .Where(b => b.CarId == carId && (b.Status == BookingStatus.PickedUp || b.Status == BookingStatus.Completed))
            .OrderByDescending(b => b.PickupDate).ThenByDescending(b => b.Id)
            .Take(100)
            .Select(b => new
            {
                b.Id,
                b.Number,
                CustomerName = b.Customer!.FullName,
                b.Status,
                b.PickupDate,
                b.ReturnDate,
                PickedUpAt = db.Handovers.Where(h => h.BookingId == b.Id && h.Type == HandoverType.Pickup).Select(h => (DateTimeOffset?)h.HandledAt).FirstOrDefault(),
                ReturnedAt = db.Handovers.Where(h => h.BookingId == b.Id && h.Type == HandoverType.Return).Select(h => (DateTimeOffset?)h.HandledAt).FirstOrDefault(),
            })
            .ToListAsync();

        // A rental still out runs until now at least (D31: an overdue rental occupies the car).
        return rows.Select(r => new IncidentBookingOptionDto(
                r.Id,
                r.Number,
                r.CustomerName,
                r.Status,
                r.PickedUpAt ?? r.PickupDate,
                r.ReturnedAt ?? (r.Status == BookingStatus.PickedUp && now > r.ReturnDate ? now : r.ReturnDate)))
            .ToList();
    }

    /// <summary>The booking whose rental covers the local time, for the form's preselection (null when none).</summary>
    public int? SuggestBooking(IReadOnlyList<IncidentBookingOptionDto> options, DateTime occurredLocal)
    {
        ArgumentNullException.ThrowIfNull(options);
        var occurred = _clock.ToUtc(occurredLocal);
        if (occurred.IsFailure)
        {
            return null;
        }

        return options.FirstOrDefault(o => o.FromUtc <= occurred.Value && occurred.Value <= o.ToUtc)?.Id;
    }

    /// <summary>A new form: now (to the minute, company-local), optionally for a car and booking.</summary>
    public IncidentEditDto NewForm(int carId = 0, int? bookingId = null)
    {
        var now = _clock.ToLocal(_clock.UtcNow).DateTime;
        return new IncidentEditDto
        {
            CarId = carId,
            BookingId = bookingId,
            OccurredLocal = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0),
        };
    }

    public async Task<Result<IncidentDetailsDto>> GetAsync(int id)
    {
        if (!CanView)
        {
            return Result<IncidentDetailsDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var row = await db.Incidents.AsNoTracking()
            .Where(i => i.Id == id)
            .Select(i => new
            {
                Incident = i,
                CarName = i.Car!.Make + " " + i.Car.Model + " " + i.Car.Year,
                i.Car.PlateNumber,
                BookingNumber = i.Booking != null ? i.Booking.Number : null,
            })
            .SingleOrDefaultAsync();
        if (row is null)
        {
            return Result<IncidentDetailsDto>.Failure(CommonErrors.NotFound);
        }

        var i = row.Incident;
        var form = new IncidentEditDto
        {
            Id = i.Id,
            CarId = i.CarId,
            BookingId = i.BookingId,
            OccurredLocal = _clock.ToLocal(i.OccurredAt).DateTime,
            Severity = i.Severity,
            Description = i.Description,
            Location = i.Location,
            PoliceReportNumber = i.PoliceReportNumber,
            EstimatedCost = i.EstimatedCost,
            RowVersion = i.RowVersion,
        };
        var files = await _attachments.ListAsync(AttachmentEntityTypes.Incident, i.Id);
        return new IncidentDetailsDto(form, i.Number, row.CarName, row.PlateNumber, row.BookingNumber, i.Status,
            i.MaintenanceRecordId is not null, files);
    }

    /// <summary>
    /// Creates (Admin, Operations, Reception) or edits (Admin, Operations; not when Closed) an incident.
    /// With <see cref="IncidentEditDto.OpenRepair"/> and no repair record yet, an open Repair record is
    /// opened from now in the same transaction, under the car lock (D31).
    /// </summary>
    public async Task<Result<int>> SaveAsync(IncidentEditDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (dto.Id == 0 ? !CanCreate : !CanManage)
        {
            return Result<int>.Failure(CommonErrors.Forbidden);
        }

        var now = _clock.UtcNow;
        var errors = new List<Error>();
        DateTimeOffset occurred = default;
        var occurredUtc = _clock.ToUtc(new DateTime(
            dto.OccurredLocal.Year, dto.OccurredLocal.Month, dto.OccurredLocal.Day, dto.OccurredLocal.Hour, dto.OccurredLocal.Minute, 0));
        if (occurredUtc.IsFailure)
        {
            errors.Add(new Error(ClockErrors.InvalidLocalTime, nameof(dto.OccurredLocal)));
        }
        else if (occurredUtc.Value > now)
        {
            errors.Add(new Error(IncidentErrors.OccurredInFuture, nameof(dto.OccurredLocal)));
        }
        else
        {
            occurred = occurredUtc.Value;
        }

        var description = Clean(dto.Description, 2000);
        if (description is null)
        {
            errors.Add(new Error(IncidentErrors.DescriptionRequired, nameof(dto.Description)));
        }

        if (dto.EstimatedCost is < 0)
        {
            errors.Add(new Error(IncidentErrors.InvalidCost, nameof(dto.EstimatedCost)));
        }

        if (errors.Count > 0)
        {
            return Result<int>.Failure(errors);
        }

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        Incident? existing = null;
        if (dto.Id != 0)
        {
            existing = await db.Incidents.SingleOrDefaultAsync(i => i.Id == dto.Id, cancellationToken);
            if (existing is null)
            {
                return Result<int>.Failure(CommonErrors.NotFound);
            }

            db.Entry(existing).Property(i => i.RowVersion).OriginalValue = dto.RowVersion;
            if (existing.Status == IncidentStatus.Closed)
            {
                return Result<int>.Failure(IncidentErrors.Closed);
            }
        }

        var carId = existing?.CarId ?? dto.CarId;
        var openRepair = dto.OpenRepair && existing?.MaintenanceRecordId is null;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Opening a maintenance record takes the car lock, like every maintenance save (D31).
        var car = openRepair
            ? await CarAvailability.LockCarAsync(db, carId, cancellationToken)
            : await db.Cars.SingleOrDefaultAsync(c => c.Id == carId, cancellationToken);
        if (car is null || (existing is null && !car.IsActive))
        {
            return Result<int>.Failure(IncidentErrors.CarNotFound, nameof(dto.CarId));
        }

        if (dto.BookingId is int bookingId
            && !await db.Bookings.AnyAsync(b => b.Id == bookingId && b.CarId == carId
                && (b.Status == BookingStatus.PickedUp || b.Status == BookingStatus.Completed), cancellationToken))
        {
            return Result<int>.Failure(IncidentErrors.BookingNotForCar, nameof(dto.BookingId));
        }

        var incident = existing ?? db.Incidents.Add(new Incident
        {
            CarId = carId,
            Number = await IncidentNumbers.NextAsync(db, _clock.Today.Year, cancellationToken),
            Status = IncidentStatus.Open,
        }).Entity;
        incident.BookingId = dto.BookingId;
        incident.OccurredAt = occurred;
        incident.Severity = dto.Severity;
        incident.Description = description!;
        incident.Location = Clean(dto.Location, 200);
        incident.PoliceReportNumber = Clean(dto.PoliceReportNumber, 50);
        incident.EstimatedCost = dto.EstimatedCost;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<int>.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (openRepair)
        {
            await OpenRepairAsync(db, incident, car, now, cancellationToken);
        }

        if (existing is null)
        {
            await NotifyCreatedAsync(db, incident, car);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        if (openRepair)
        {
            await _carStatus.RefreshAsync(carId);
        }

        return incident.Id;
    }

    /// <summary>Open → UnderReview, Open → Closed, UnderReview → Closed (Admin, Operations); sends the loaded version.</summary>
    public async Task<Result> SetStatusAsync(int id, IncidentStatus status, byte[] rowVersion)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var incident = await db.Incidents.SingleOrDefaultAsync(i => i.Id == id);
        if (incident is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        db.Entry(incident).Property(i => i.RowVersion).OriginalValue = rowVersion;
        if (!IsAllowed(incident.Status, status))
        {
            return Result.Failure(incident.Status == IncidentStatus.Closed ? IncidentErrors.Closed : IncidentErrors.InvalidTransition);
        }

        incident.Status = status;
        if (status == IncidentStatus.Closed)
        {
            incident.ClosedAt = _clock.UtcNow;
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        return Result.Success();
    }

    public static bool IsAllowed(IncidentStatus from, IncidentStatus to) => (from, to) switch
    {
        (IncidentStatus.Open, IncidentStatus.UnderReview) => true,
        (IncidentStatus.Open, IncidentStatus.Closed) => true,
        (IncidentStatus.UnderReview, IncidentStatus.Closed) => true,
        _ => false,
    };

    /// <summary>
    /// Soft delete with its files (D8): Admin only, and only while Open (to fix an entry mistake). A repair
    /// record opened from it stays: it is managed on the maintenance screen.
    /// </summary>
    public async Task<Result> DeleteAsync(int id)
    {
        if (!CanDelete)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var incident = await db.Incidents.SingleOrDefaultAsync(i => i.Id == id);
        if (incident is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (incident.Status != IncidentStatus.Open)
        {
            return Result.Failure(IncidentErrors.DeleteOnlyOpen);
        }

        await AttachmentService.SoftDeleteAllAsync(db, AttachmentEntityTypes.Incident, incident.Id);
        db.Incidents.Remove(incident);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    /// <summary>
    /// Stores a private file: a photo (jpg/png/webp, as uploaded) or a PDF such as the police report
    /// (D12, D17); at most <see cref="UploadOptions.MaxFilesPerIncident"/>.
    /// </summary>
    public async Task<Result<AttachmentDto>> UploadFileAsync(int id, string? fileName, Stream content, CancellationToken cancellationToken = default)
    {
        if (!CanCreate)
        {
            return Result<AttachmentDto>.Failure(CommonErrors.Forbidden);
        }

        await using (var db = await _contextFactory.CreateDbContextAsync(cancellationToken))
        {
            var status = await db.Incidents.Where(i => i.Id == id).Select(i => (IncidentStatus?)i.Status).SingleOrDefaultAsync(cancellationToken);
            if (status is null)
            {
                return Result<AttachmentDto>.Failure(CommonErrors.NotFound);
            }

            if (!CanAddFiles(status.Value))
            {
                return Result<AttachmentDto>.Failure(CommonErrors.Forbidden);
            }

            var count = await db.Attachments.CountAsync(
                a => a.EntityType == AttachmentEntityTypes.Incident && a.EntityId == id, cancellationToken);
            if (count >= _uploadOptions.MaxFilesPerIncident)
            {
                return Result<AttachmentDto>.Failure(IncidentErrors.TooManyFiles);
            }
        }

        return await _attachments.StorePrivateAsync(AttachmentEntityTypes.Incident, id, AttachmentKind.Other, fileName, content,
            cancellationToken, UploadKind.IncidentFile);
    }

    /// <summary>Soft deletes a file (Admin only: the files are evidence, as handover photos are, D56).</summary>
    public async Task<Result> DeleteFileAsync(int id, long attachmentId)
    {
        if (!CanDelete)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        return await _attachments.SoftDeleteAsync(AttachmentEntityTypes.Incident, id, attachmentId);
    }

    /// <summary>
    /// The open Repair record from now, linked to the incident; held bookings it overlaps are emailed to
    /// operations (D31), in the caller's transaction.
    /// </summary>
    private async Task OpenRepairAsync(AppDbContext db, Incident incident, Car car, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var notes = $"{incident.Number}: {incident.Description}";
        var record = db.MaintenanceRecords.Add(new MaintenanceRecord
        {
            CarId = car.Id,
            Type = MaintenanceType.Repair,
            StartDate = now,
            Notes = notes.Length > 2000 ? notes[..2000] : notes,
        }).Entity;
        await db.SaveChangesAsync(cancellationToken);
        incident.MaintenanceRecordId = record.Id;

        var overlapped = await MaintenanceService.NewlyOverlappedAsync(db, car.Id, null, record.StartDate, null, now);
        if (overlapped.Count > 0)
        {
            await _maintenance.NotifyOverlapAsync(db, record, car, overlapped.Select(b => b.Number).ToList());
        }
    }

    /// <summary>The new-incident email to operations (D33), in the company's default language, in the caller's context.</summary>
    private async Task NotifyCreatedAsync(AppDbContext db, Incident incident, Car car)
    {
        // D72: the in-app alert for staff, written whether or not operations emails are set.
        await Alerts.StaffAlertWriter.AddAsync(db, new Alerts.StaffAlert
        {
            Kind = Alerts.StaffAlertKind.IncidentCreated,
            IncidentId = incident.Id,
            Number = incident.Number,
            CarLabel = $"{car.Make} {car.Model}",
            Plate = car.PlateNumber,
        });

        var (recipients, language) = await OperationsRecipients.LoadAsync(db);
        if (recipients.Count == 0)
        {
            return;
        }

        var english = language == Languages.English;
        var culture = english ? DisplayCultures.English : DisplayCultures.Arabic;
        var bookingNumber = incident.BookingId is int bookingId
            ? await db.Bookings.Where(b => b.Id == bookingId).Select(b => b.Number).SingleAsync()
            : null;
        var reportedBy = _currentUser.UserId is int userId
            ? await db.Users.Where(u => u.Id == userId).Select(u => u.FullName).SingleOrDefaultAsync()
            : null;
        var values = new Dictionary<string, string>
        {
            ["IncidentNumber"] = incident.Number,
            ["Car"] = $"{car.Make} {car.Model} ({car.PlateNumber})",
            ["Occurred"] = _clock.ToLocal(incident.OccurredAt).ToString("dddd d MMMM yyyy HH:mm", culture),
            ["Severity"] = SeverityName(incident.Severity, english),
            ["Location"] = incident.Location ?? "-",
            ["Number"] = bookingNumber ?? "-",
            ["Description"] = incident.Description,
            ["ReportedBy"] = string.IsNullOrWhiteSpace(reportedBy) ? "-" : reportedBy,
            [EmailRenderer.LinkPlaceholder] = _links.PageUrl(OperationsPage) ?? string.Empty,
        };
        foreach (var recipient in recipients)
        {
            await _outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.IncidentCreated, language, recipient, values,
                nameof(Incident), incident.Id);
        }
    }

    private static string SeverityName(IncidentSeverity severity, bool english) => severity switch
    {
        IncidentSeverity.Low => english ? "Low" : "منخفضة",
        IncidentSeverity.Medium => english ? "Medium" : "متوسطة",
        _ => english ? "High" : "عالية",
    };

    private static IQueryable<IncidentListDto> Project(IQueryable<Incident> query) => query.Select(Projection);

    private static readonly System.Linq.Expressions.Expression<Func<Incident, IncidentListDto>> Projection =
        i => new IncidentListDto(
            i.Id,
            i.Number,
            i.Car!.Make + " " + i.Car.Model + " " + i.Car.Year,
            i.Car.PlateNumber,
            i.Booking != null ? i.Booking.Number : null,
            i.OccurredAt,
            i.Severity,
            i.Status,
            i.Description,
            i.MaintenanceRecordId != null,
            i.RowVersion);

    private static string? Clean(string? value, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}
