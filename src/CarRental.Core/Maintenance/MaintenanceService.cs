using System.Globalization;
using CarRental.Core.Attachments;
using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Fleet;
using CarRental.Core.Notifications;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Maintenance;

/// <summary>
/// Maintenance records (D31, D32; Instructions §5: Admin and Operations manage, Reception views). A record
/// blocks bookings for its period plus the turnaround; an open record blocks from its start until closed.
/// Saving takes the car lock (D31), so a booking and a record can never be saved for the same time at
/// once. A record that newly overlaps held bookings is saved only when staff accept the warning, and
/// operations are emailed the affected booking numbers so the bookings can be moved (D43).
/// </summary>
public class MaintenanceService
{
    private static readonly string[] ViewRoles = [AppRoles.Admin, AppRoles.Operations, AppRoles.Reception];
    private static readonly string[] ManageRoles = [AppRoles.Admin, AppRoles.Operations];

    /// <summary>The staff maintenance page, linked from the overlap email (D33).</summary>
    public const string OperationsPage = "admin/maintenance";

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly AttachmentService _attachments;
    private readonly NotificationOutbox _outbox;
    private readonly CarStatusService _carStatus;
    private readonly IAccountLinkBuilder _links;

    public MaintenanceService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        AttachmentService attachments,
        NotificationOutbox outbox,
        CarStatusService carStatus,
        IAccountLinkBuilder links)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _attachments = attachments;
        _outbox = outbox;
        _carStatus = carStatus;
        _links = links;
    }

    public bool CanManage => ManageRoles.Any(_currentUser.IsInRole);

    private bool CanView => ViewRoles.Any(_currentUser.IsInRole);

    public async Task<Result<PagedResult<MaintenanceListDto>>> ListAsync(MaintenanceFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!CanView)
        {
            return Result<PagedResult<MaintenanceListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var query = db.MaintenanceRecords.AsNoTracking();
        if (filter.OpenOnly)
        {
            query = query.Where(m => m.EndDate == null);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var plate = Fleet.Car.NormalizePlate(term);
            var key = ArabicSearch.Normalize(term); // D68
            query = query.Where(m => m.Car!.NormalizedPlate.Contains(plate) || m.Car.SearchText.Contains(key));
        }

        return await ListSort.PageAsync(query, filter.Page, m => new MaintenanceListDto(
                m.Id,
                m.Car!.Make + " " + m.Car.Model + " " + m.Car.Year,
                m.Car.PlateNumber,
                m.Type,
                m.StartDate,
                m.EndDate,
                m.Cost,
                m.Notes,
                m.RowVersion));
    }

    /// <summary>Sortable columns of the maintenance list (D69); newest created first by default (UI guidelines §5).</summary>
    public static SortMap<MaintenanceRecord> ListSort { get; } =
        new SortMap<MaintenanceRecord>(q => q.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id), q => q.ThenByDescending(m => m.Id))
            .Add("car", m => m.Car!.Make + " " + m.Car.Model)
            .Add("type", m => m.Type)
            .Add("start", m => m.StartDate)
            .Add("end", m => m.EndDate)
            .Add("cost", m => m.Cost);

    /// <summary>Active cars for the create form (retired cars are hidden everywhere, D32).</summary>
    public async Task<Result<IReadOnlyList<MaintenanceCarOptionDto>>> CarOptionsAsync()
    {
        if (!CanView)
        {
            return Result<IReadOnlyList<MaintenanceCarOptionDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        return await db.Cars.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Make).ThenBy(c => c.Model).ThenBy(c => c.PlateNumber)
            .Select(c => new MaintenanceCarOptionDto(c.Id, c.Make, c.Model, c.Year, c.PlateNumber))
            .ToListAsync();
    }

    public async Task<Result<MaintenanceDetailsDto>> GetAsync(int id)
    {
        if (!CanView)
        {
            return Result<MaintenanceDetailsDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var row = await db.MaintenanceRecords.AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => new
            {
                m.Id,
                m.CarId,
                m.Type,
                m.StartDate,
                m.EndDate,
                m.Cost,
                m.Notes,
                m.RowVersion,
                CarName = m.Car!.Make + " " + m.Car.Model + " " + m.Car.Year,
                m.Car.PlateNumber,
            })
            .SingleOrDefaultAsync();
        if (row is null)
        {
            return Result<MaintenanceDetailsDto>.Failure(CommonErrors.NotFound);
        }

        var form = new MaintenanceEditDto
        {
            Id = row.Id,
            CarId = row.CarId,
            Type = row.Type,
            StartLocal = _clock.ToLocal(row.StartDate).DateTime,
            EndLocal = row.EndDate is DateTimeOffset end ? _clock.ToLocal(end).DateTime : null,
            Cost = row.Cost,
            Notes = row.Notes,
            RowVersion = row.RowVersion,
        };
        var files = await _attachments.ListAsync(AttachmentEntityTypes.Maintenance, row.Id);
        return new MaintenanceDetailsDto(form, row.CarName, row.PlateNumber, row.EndDate is null, files);
    }

    /// <summary>
    /// Held bookings (D31) that the form's period would newly overlap, with the turnaround: all of them for
    /// a new record, only those the saved period did not already overlap for an edit. A hint for the
    /// warning; <see cref="SaveAsync"/> decides again under the car lock.
    /// </summary>
    public async Task<Result<IReadOnlyList<string>>> NewlyOverlappedBookingsAsync(MaintenanceEditDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanView)
        {
            return Result<IReadOnlyList<string>>.Failure(CommonErrors.Forbidden);
        }

        var period = Period(dto);
        if (period.IsFailure)
        {
            return Result<IReadOnlyList<string>>.FromFailure(period);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var existing = dto.Id == 0 ? null : await db.MaintenanceRecords.AsNoTracking().SingleOrDefaultAsync(m => m.Id == dto.Id);
        var carId = existing?.CarId ?? dto.CarId;
        var numbers = await NewlyOverlappedAsync(db, carId, existing, period.Value.Start, period.Value.End, _clock.UtcNow);
        return Result<IReadOnlyList<string>>.Success(numbers.Select(b => b.Number).ToList());
    }

    /// <summary>
    /// Creates or edits a record under the car lock (D31). When the period newly overlaps held bookings the
    /// save is refused with <see cref="MaintenanceErrors.OverlapsBookings"/> unless
    /// <paramref name="acceptOverlap"/> is set; then it is saved and operations are emailed the booking
    /// numbers in the same transaction (D33).
    /// </summary>
    public async Task<Result<int>> SaveAsync(MaintenanceEditDto dto, bool acceptOverlap, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanManage)
        {
            return Result<int>.Failure(CommonErrors.Forbidden);
        }

        var period = Period(dto);
        if (period.IsFailure)
        {
            return Result<int>.FromFailure(period);
        }

        var (start, end) = period.Value;

        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        MaintenanceRecord? existing = null;
        if (dto.Id != 0)
        {
            existing = await db.MaintenanceRecords.SingleOrDefaultAsync(m => m.Id == dto.Id, cancellationToken);
            if (existing is null)
            {
                return Result<int>.Failure(CommonErrors.NotFound);
            }

            db.Entry(existing).Property(m => m.RowVersion).OriginalValue = dto.RowVersion;
        }

        var carId = existing?.CarId ?? dto.CarId;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var car = await CarAvailability.LockCarAsync(db, carId, cancellationToken);
        if (car is null || (existing is null && !car.IsActive))
        {
            return Result<int>.Failure(MaintenanceErrors.CarNotFound, nameof(dto.CarId));
        }

        var overlapped = await NewlyOverlappedAsync(db, carId, existing, start, end, _clock.UtcNow);
        if (overlapped.Count > 0 && !acceptOverlap)
        {
            return Result<int>.Failure(MaintenanceErrors.OverlapsBookings);
        }

        var record = existing ?? db.MaintenanceRecords.Add(new MaintenanceRecord { CarId = carId }).Entity;
        record.Type = dto.Type;
        record.StartDate = start;
        record.EndDate = end;
        record.Cost = dto.Cost;
        record.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<int>.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (overlapped.Count > 0)
        {
            await NotifyOverlapAsync(db, record, car, overlapped.Select(b => b.Number).ToList());
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        await _carStatus.RefreshAsync(carId);
        return record.Id;
    }

    /// <summary>Closes an open record now; the car is free again after the turnaround (D31).</summary>
    public async Task<Result> CloseAsync(int id, byte[] rowVersion)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var record = await db.MaintenanceRecords.SingleOrDefaultAsync(m => m.Id == id);
        if (record is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        db.Entry(record).Property(m => m.RowVersion).OriginalValue = rowVersion;
        if (record.EndDate is not null)
        {
            return Result.Failure(MaintenanceErrors.AlreadyClosed);
        }

        var now = _clock.UtcNow;
        if (now <= record.StartDate)
        {
            return Result.Failure(MaintenanceErrors.CloseBeforeStart);
        }

        record.EndDate = now;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        await _carStatus.RefreshAsync(record.CarId);
        return Result.Success();
    }

    /// <summary>Soft delete together with its files (D8).</summary>
    public async Task<Result> DeleteAsync(int id)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var record = await db.MaintenanceRecords.SingleOrDefaultAsync(m => m.Id == id);
        if (record is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        await AttachmentService.SoftDeleteAllAsync(db, AttachmentEntityTypes.Maintenance, record.Id);
        db.MaintenanceRecords.Remove(record);
        await db.SaveChangesAsync();
        await _carStatus.RefreshAsync(record.CarId);
        return Result.Success();
    }

    /// <summary>Stores a private maintenance file (invoice, report: jpg/png/webp/pdf, D17).</summary>
    public async Task<Result<AttachmentDto>> UploadFileAsync(int id, string? fileName, Stream content, CancellationToken cancellationToken = default)
    {
        if (!CanManage)
        {
            return Result<AttachmentDto>.Failure(CommonErrors.Forbidden);
        }

        await using (var db = await _contextFactory.CreateDbContextAsync(cancellationToken))
        {
            if (!await db.MaintenanceRecords.AnyAsync(m => m.Id == id, cancellationToken))
            {
                return Result<AttachmentDto>.Failure(CommonErrors.NotFound);
            }
        }

        return await _attachments.StorePrivateAsync(AttachmentEntityTypes.Maintenance, id, AttachmentKind.Other, fileName, content, cancellationToken);
    }

    public async Task<Result> DeleteFileAsync(int id, long attachmentId)
    {
        if (!CanManage)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        return await _attachments.SoftDeleteAsync(AttachmentEntityTypes.Maintenance, id, attachmentId);
    }

    /// <summary>
    /// Held bookings of the car overlapping [start, end] (open = no end) with the turnaround, minus those
    /// the record's saved period already overlapped (they were reported when it was saved).
    /// </summary>
    internal static async Task<IReadOnlyList<(int Id, string Number)>> NewlyOverlappedAsync(
        AppDbContext db, int carId, MaintenanceRecord? saved, DateTimeOffset start, DateTimeOffset? end, DateTimeOffset now)
    {
        var settings = await BookingService.SettingsAsync(db);
        var after = await OverlappedAsync(db, carId, start, end, settings.TurnaroundMinutes, now);
        if (saved is null || after.Count == 0)
        {
            return after;
        }

        var before = await OverlappedAsync(db, carId, saved.StartDate, saved.EndDate, settings.TurnaroundMinutes, now);
        return after.Where(b => !before.Any(x => x.Id == b.Id)).ToList();
    }

    private static async Task<IReadOnlyList<(int Id, string Number)>> OverlappedAsync(
        AppDbContext db, int carId, DateTimeOffset start, DateTimeOffset? end, int turnaroundMinutes, DateTimeOffset now)
    {
        var rows = await CarAvailability.Conflicting(db, start, end ?? CarAvailability.OpenEnd, turnaroundMinutes, now)
            .Where(b => b.CarId == carId)
            .OrderBy(b => b.PickupDate)
            .Select(b => new { b.Id, b.Number })
            .ToListAsync();
        return rows.Select(r => (r.Id, r.Number)).ToList();
    }

    /// <summary>Operations email listing the bookings a maintenance period now overlaps (D33), in the caller's context.</summary>
    internal async Task NotifyOverlapAsync(AppDbContext db, MaintenanceRecord record, Fleet.Car car, IReadOnlyList<string> bookingNumbers)
    {
        // D72: the in-app alert for staff, written whether or not operations emails are set.
        await Alerts.StaffAlertWriter.AddAsync(db, new Alerts.StaffAlert
        {
            Kind = Alerts.StaffAlertKind.MaintenanceOverlapsBookings,
            MaintenanceRecordId = record.Id,
            CarLabel = $"{car.Make} {car.Model}",
            Plate = car.PlateNumber,
            Count = bookingNumbers.Count,
        });

        var (recipients, language) = await OperationsRecipients.LoadAsync(db);
        if (recipients.Count == 0)
        {
            return;
        }

        var english = language == Languages.English;
        var culture = english ? DisplayCultures.English : DisplayCultures.Arabic;
        string When(DateTimeOffset utc) => _clock.ToLocal(utc).ToString("dddd d MMMM yyyy HH:mm", culture);
        var values = new Dictionary<string, string>
        {
            ["Car"] = $"{car.Make} {car.Model} ({car.PlateNumber})",
            ["Start"] = When(record.StartDate),
            ["End"] = record.EndDate is DateTimeOffset end ? When(end) : english ? "open (no end date yet)" : "مفتوحة (بدون تاريخ انتهاء بعد)",
            ["Bookings"] = string.Join(", ", bookingNumbers),
            [EmailRenderer.LinkPlaceholder] = _links.PageUrl(OperationsPage) ?? string.Empty,
        };
        foreach (var recipient in recipients)
        {
            await _outbox.EnqueueEmailAsync(db, NotificationTemplateKeys.MaintenanceOverlapsBookings, language, recipient, values,
                nameof(MaintenanceRecord), record.Id);
        }
    }

    /// <summary>The form's period in UTC (D52): valid local times, end after start when given.</summary>
    private Result<(DateTimeOffset Start, DateTimeOffset? End)> Period(MaintenanceEditDto dto)
    {
        var start = _clock.ToUtc(dto.StartLocal);
        if (start.IsFailure)
        {
            return Result<(DateTimeOffset, DateTimeOffset?)>.Failure(ClockErrors.InvalidLocalTime, nameof(dto.StartLocal));
        }

        if (dto.EndLocal is not DateTime endLocal)
        {
            return Result<(DateTimeOffset, DateTimeOffset?)>.Success((start.Value, null));
        }

        var end = _clock.ToUtc(endLocal);
        if (end.IsFailure)
        {
            return Result<(DateTimeOffset, DateTimeOffset?)>.Failure(ClockErrors.InvalidLocalTime, nameof(dto.EndLocal));
        }

        return end.Value <= start.Value
            ? Result<(DateTimeOffset, DateTimeOffset?)>.Failure(MaintenanceErrors.EndNotAfterStart, nameof(dto.EndLocal))
            : Result<(DateTimeOffset, DateTimeOffset?)>.Success((start.Value, end.Value));
    }
}
