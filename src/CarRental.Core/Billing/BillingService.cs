using CarRental.Core.Bookings;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Billing;

/// <summary>
/// Staff billing (D24, D39, D40, Instructions §5): Admin and Accountant record cash and card payments,
/// Reception records cash only; refunds and corrections (void + reissue, D8) are Admin and Accountant.
/// The deposit is collected and settled in the pickup and return handovers (BookingService). Every action
/// takes the booking or invoice version the screen loaded and changes nothing if it moved since (D55); a
/// payment also bumps the booking's version, so two payments recorded at once cannot overpay.
/// </summary>
public class BillingService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly Invoicing _invoicing;
    private readonly BookingService _bookings;
    private readonly IClock _clock;

    public BillingService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        Invoicing invoicing,
        BookingService bookings,
        IClock clock)
    {
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _invoicing = invoicing;
        _bookings = bookings;
        _clock = clock;
    }

    public bool CanView => AppRoles.Staff.Any(_currentUser.IsInRole);

    public bool CanRecordPayment => CanRecordCard || _currentUser.IsInRole(AppRoles.Reception);

    public bool CanRecordCard => _currentUser.IsInRole(AppRoles.Admin) || _currentUser.IsInRole(AppRoles.Accountant);

    /// <summary>Refunds and invoice corrections (void + reissue).</summary>
    public bool CanCorrect => CanRecordCard;

    public async Task<Result<BookingBillingDto>> GetBookingBillingAsync(int bookingId)
    {
        if (!CanView)
        {
            return Result<BookingBillingDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var booking = await db.Bookings.AsNoTracking().SingleOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
        {
            return Result<BookingBillingDto>.Failure(CommonErrors.NotFound);
        }

        var invoices = await db.Invoices.AsNoTracking().Where(i => i.BookingId == bookingId).OrderBy(i => i.Id).ToListAsync();
        var payments = await db.Payments.AsNoTracking().Where(p => p.BookingId == bookingId).OrderBy(p => p.Id).ToListAsync();
        var current = invoices.LastOrDefault(i => i.Status != InvoiceStatus.Void);
        var users = await UserNamesAsync(db, payments.Select(p => p.CreatedBy));
        var numbers = invoices.ToDictionary(i => i.Id, i => i.Number);

        return new BookingBillingDto(
            booking.Id,
            booking.RowVersion,
            booking.DepositAmount,
            Invoicing.Money(booking, current, payments),
            invoices.Select(i => new InvoiceSummaryDto(i.Id, i.Number, i.Type, i.Status, i.IssueDate, i.Total,
                payments.Where(p => p.InvoiceId == i.Id).Sum(p => p.PaidEffect), i.VoidCause, i.VoidReason)).ToList(),
            payments.Select(p => new PaymentDto(p.Id, p.Kind, p.Method, p.Status, p.Amount, p.PaidAt,
                p.InvoiceId is int invoiceId ? numbers.GetValueOrDefault(invoiceId) : null,
                p.CreatedBy is int by ? users.GetValueOrDefault(by) : null, p.Notes, p.NeedsRefund)).ToList(),
            CanRecordPayment,
            CanRecordCard,
            CanCorrect,
            CanCorrect);
    }

    /// <summary>
    /// A cash or card payment toward what the booking owes now (D39): its current invoice, or its total while
    /// Pending (allocated when the invoice is issued). At most the balance due. Once the payments reach the
    /// required amount (D23: the advance percent or the total), a running payment deadline is cleared (D50,
    /// D51). Refused while a deadline has passed: the booking no longer holds the car (D44, D45).
    /// </summary>
    public async Task<Result> RecordPaymentAsync(int bookingId, PaymentRecordDto dto, byte[] bookingRowVersion)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanRecordPayment)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        if (dto.Method is not (PaymentMethod.Cash or PaymentMethod.Card) || (dto.Method == PaymentMethod.Card && !CanRecordCard))
        {
            return Result.Failure(BillingErrors.MethodNotAllowed, nameof(dto.Method));
        }

        if (!IsMoney(dto.Amount))
        {
            return Result.Failure(BillingErrors.AmountInvalid, nameof(dto.Amount));
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var (booking, invoice, payments, error) = await LoadAsync(db, bookingId, bookingRowVersion);
        if (error is not null)
        {
            return Result.Failure([error]);
        }

        if (booking!.Status is BookingStatus.Pending or BookingStatus.Confirmed && booking.ExpiresAt <= _clock.UtcNow)
        {
            return Result.Failure(BookingErrors.DeadlinePassed);
        }

        var money = Invoicing.Money(booking, invoice, payments!);
        if (money.BalanceDue <= 0m)
        {
            return Result.Failure(BillingErrors.NothingDue);
        }

        if (dto.Amount > money.BalanceDue)
        {
            return Result.Failure(BillingErrors.AmountAboveBalance, nameof(dto.Amount));
        }

        _invoicing.AddPayment(db, payments!, booking, invoice, PaymentKind.Payment, dto.Amount, dto.Method, Clean(dto.Notes));
        await _bookings.NotifyPaymentReceivedAsync(db, booking, dto.Amount);
        if (booking.ExpiresAt is not null)
        {
            var settings = await BookingService.SettingsAsync(db);
            if (Invoicing.NetPaid(payments!) >= Invoicing.RequiredPayment(settings, money.Due))
            {
                await _bookings.OnRequiredPaymentReceivedAsync(db, booking);
            }
        }

        return await SaveAsync(db, booking);
    }

    /// <summary>
    /// A manual refund of paid money (D24, D50): at most what was paid beyond what the booking owes now (for
    /// a cancelled booking: everything the fee did not take). Online = refunded in the gateway dashboard.
    /// </summary>
    public async Task<Result> RecordRefundAsync(int bookingId, RefundRecordDto dto, byte[] bookingRowVersion)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanCorrect)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        if (!Enum.IsDefined(dto.Method))
        {
            return Result.Failure(BillingErrors.MethodNotAllowed, nameof(dto.Method));
        }

        if (!IsMoney(dto.Amount))
        {
            return Result.Failure(BillingErrors.AmountInvalid, nameof(dto.Amount));
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var (booking, invoice, payments, error) = await LoadAsync(db, bookingId, bookingRowVersion);
        if (error is not null)
        {
            return Result.Failure([error]);
        }

        // D45: an Online refund first gives back online money flagged NeedsRefund, whole payments oldest first;
        // the rest (or a cash/card refund) comes out of what was paid beyond what the booking owes.
        var money = Invoicing.Money(booking!, invoice, payments!);
        var flagged = dto.Method == PaymentMethod.Online
            ? payments!.Where(p => p.NeedsRefund && p.Status == PaymentStatus.Succeeded).OrderBy(p => p.PaidAt).ThenBy(p => p.Id).ToList()
            : [];
        if (money.RefundDue <= 0m && flagged.Count == 0)
        {
            return Result.Failure(BillingErrors.NothingToRefund);
        }

        var rest = dto.Amount;
        var cleared = new List<Payment>();
        foreach (var payment in flagged.TakeWhile(p => p.Amount <= rest))
        {
            cleared.Add(payment);
            rest -= payment.Amount;
        }

        if (rest > money.RefundDue)
        {
            return Result.Failure(BillingErrors.AmountAboveRefundable, nameof(dto.Amount));
        }

        var notes = Clean(dto.Notes);
        foreach (var payment in cleared)
        {
            payment.Status = PaymentStatus.Refunded;
            payment.NeedsRefund = false;
            payment.Notes = notes is null ? payment.Notes : Clean($"{payment.Notes} — {notes}");
        }

        if (rest > 0m)
        {
            _invoicing.AddPayment(db, payments!, booking!, invoice, PaymentKind.Refund, rest, dto.Method, notes);
        }

        return await SaveAsync(db, booking!);
    }

    /// <summary>
    /// Correction (D8): voids the invoice with a reason and issues a new one of the same type with the given
    /// lines; the payments move to it. Allowed on any non-void invoice, also after Completed.
    /// </summary>
    public async Task<Result<int>> ReissueAsync(int invoiceId, InvoiceReissueDto dto, byte[] invoiceRowVersion)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanCorrect)
        {
            return Result<int>.Failure(CommonErrors.Forbidden);
        }

        var errors = LineErrors(dto);
        if (errors.Count > 0)
        {
            return Result<int>.Failure(errors);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var invoice = await db.Invoices.SingleOrDefaultAsync(i => i.Id == invoiceId);
        if (invoice is null)
        {
            return Result<int>.Failure(CommonErrors.NotFound);
        }

        if (!invoice.RowVersion.AsSpan().SequenceEqual(invoiceRowVersion))
        {
            return Result<int>.Failure(CommonErrors.ConcurrencyConflict);
        }

        if (invoice.Status == InvoiceStatus.Void)
        {
            return Result<int>.Failure(BillingErrors.InvoiceVoid);
        }

        var booking = await db.Bookings.SingleAsync(b => b.Id == invoice.BookingId);
        await using var transaction = await db.Database.BeginTransactionAsync();
        await _invoicing.VoidCurrentAsync(db, booking.Id, InvoiceVoidCause.Correction, dto.Reason.Trim());
        db.Entry(booking).State = EntityState.Modified; // the booking's version moves: open screens reload
        try
        {
            await db.SaveChangesAsync(); // the void first: one current invoice at a time (D39)
            var lines = dto.Lines.Select(l =>
            {
                var line = Invoicing.Line(l.Kind, l.Quantity, l.UnitPrice, l.IsTaxable);
                line.Description = string.IsNullOrWhiteSpace(l.Description) ? null : l.Description.Trim();
                return line;
            }).ToList();
            var next = await _invoicing.IssueAsync(db, booking, invoice.Type, lines);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return next.Id;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<int>.Failure(CommonErrors.ConcurrencyConflict);
        }
    }

    /// <summary>One invoice for the staff view and print (any staff role).</summary>
    public async Task<Result<InvoiceDto>> GetInvoiceAsync(int invoiceId)
    {
        if (!CanView)
        {
            return Result<InvoiceDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var invoice = await InvoiceAsync(db, db.Invoices.Where(i => i.Id == invoiceId));
        return invoice is null ? Result<InvoiceDto>.Failure(CommonErrors.NotFound) : invoice;
    }

    /// <summary>Staff invoice list: newest first, filtered by number, customer, status, type and local issue day.</summary>
    public async Task<Result<PagedResult<InvoiceListDto>>> ListInvoicesAsync(InvoiceFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!CanView)
        {
            return Result<PagedResult<InvoiceListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var query = db.Invoices.AsNoTracking();
        if (filter.Status is { } status)
        {
            query = query.Where(i => i.Status == status);
        }

        if (filter.Type is { } type)
        {
            query = query.Where(i => i.Type == type);
        }

        if (filter.IssuedFrom is { } from)
        {
            var start = _clock.GetUtcRange(from).StartUtc;
            query = query.Where(i => i.IssueDate >= start);
        }

        if (filter.IssuedTo is { } to)
        {
            var end = _clock.GetUtcRange(to).EndUtc;
            query = query.Where(i => i.IssueDate < end);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var key = ArabicSearch.Normalize(term); // D68
            query = query.Where(i => i.Number.Contains(term) || i.Booking!.Number.Contains(term) || i.SearchCustomerName.Contains(key));
        }

        return await InvoiceSort.PageAsync(query, filter.Page, i => new InvoiceListDto(i.Id, i.Number, i.Type, i.Status, i.IssueDate, i.Booking!.Number, i.CustomerName, i.Total,
            db.Payments.Where(p => p.InvoiceId == i.Id && p.Status == PaymentStatus.Succeeded)
                .Sum(p => p.Kind == PaymentKind.Refund ? -p.Amount : p.Amount)));
    }

    /// <summary>Sortable columns of the invoices list (D69); newest created first by default (UI guidelines §5).</summary>
    public static SortMap<Invoice> InvoiceSort { get; } =
        new SortMap<Invoice>(q => q.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id), q => q.ThenByDescending(i => i.Id))
            .Add("number", i => i.Number)
            .Add("booking", i => i.Booking!.Number)
            .Add("customer", i => i.CustomerName)
            .Add("issued", i => i.IssueDate)
            .Add("type", i => i.Type)
            .Add("total", i => i.Total)
            .Add("status", i => i.Status);

    /// <summary>The signed-in renter's invoices, non-void only (D14): never another customer's.</summary>
    public async Task<Result<IReadOnlyList<MyInvoiceDto>>> MyInvoicesAsync()
    {
        if (!_currentUser.IsInRole(AppRoles.Customer) || _currentUser.UserId is not int userId)
        {
            return Result<IReadOnlyList<MyInvoiceDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var customerIds = db.Customers.Where(c => c.ApplicationUserId == userId).Select(c => c.Id);
        var items = await db.Invoices.AsNoTracking()
            .Where(i => customerIds.Contains(i.CustomerId) && i.Status != InvoiceStatus.Void)
            .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id)
            .Select(i => new MyInvoiceDto(i.Id, i.BookingId, i.Number, i.Type, i.Status, i.IssueDate, i.Total))
            .ToListAsync();
        return items;
    }

    /// <summary>One of the signed-in renter's own non-void invoices; anything else looks missing (D14, D48).</summary>
    public async Task<Result<InvoiceDto>> GetMyInvoiceAsync(int invoiceId)
    {
        if (!_currentUser.IsInRole(AppRoles.Customer) || _currentUser.UserId is not int userId)
        {
            return Result<InvoiceDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var customerIds = db.Customers.Where(c => c.ApplicationUserId == userId).Select(c => c.Id);
        var invoice = await InvoiceAsync(db, db.Invoices.Where(i =>
            i.Id == invoiceId && customerIds.Contains(i.CustomerId) && i.Status != InvoiceStatus.Void), forRenter: true);
        return invoice is null ? Result<InvoiceDto>.Failure(CommonErrors.NotFound) : invoice;
    }

    private async Task<InvoiceDto?> InvoiceAsync(AppDbContext db, IQueryable<Invoice> query, bool forRenter = false)
    {
        var invoice = await query.AsNoTracking().Include(i => i.Lines).Include(i => i.Booking!).ThenInclude(b => b.Car).SingleOrDefaultAsync();
        if (invoice is null)
        {
            return null;
        }

        var payments = await db.Payments.AsNoTracking().Where(p => p.InvoiceId == invoice.Id).OrderBy(p => p.PaidAt).ToListAsync();
        var booking = invoice.Booking!;
        return new InvoiceDto
        {
            Id = invoice.Id,
            Number = invoice.Number,
            Type = invoice.Type,
            Status = invoice.Status,
            IssueDate = invoice.IssueDate,
            BookingNumber = booking.Number,
            PickupDate = booking.PickupDate,
            ReturnDate = booking.ReturnDate,
            CarName = $"{booking.Car!.Make} {booking.Car.Model} {booking.Car.Year}",
            PlateNumber = booking.Car.PlateNumber,
            LateHours = booking.LateHours,
            CustomerName = invoice.CustomerName,
            CustomerPhone = invoice.CustomerPhone,
            CustomerNationalId = invoice.CustomerNationalId,
            CompanyNameAr = invoice.CompanyNameAr,
            CompanyNameEn = invoice.CompanyNameEn,
            CompanyPhone = invoice.CompanyPhone,
            CompanyEmail = invoice.CompanyEmail,
            CompanyAddress = invoice.CompanyAddress,
            TaxRegistrationNumber = invoice.TaxRegistrationNumber,
            CompanyLogoPath = invoice.CompanyLogoPath,
            TaxPercent = invoice.TaxPercent,
            Subtotal = invoice.Subtotal,
            TaxAmount = invoice.TaxAmount,
            Total = invoice.Total,
            Paid = payments.Sum(p => p.PaidEffect),
            VoidedAt = invoice.VoidedAt,
            VoidCause = invoice.VoidCause,
            VoidReason = invoice.VoidReason,
            Lines = invoice.Lines.OrderBy(l => l.SortOrder)
                .Select(l => new InvoiceLineDto(l.Kind, l.Description, l.Quantity, l.UnitPrice, l.Amount, l.IsTaxable)).ToList(),
            Payments = payments.Where(p => p.Status == PaymentStatus.Succeeded)
                .Select(p => new InvoicePaymentDto(p.Kind, p.Method, p.Amount, p.PaidAt)).ToList(),
            RowVersion = invoice.RowVersion,
            CanCorrect = !forRenter && CanCorrect && invoice.Status != InvoiceStatus.Void,
        };
    }

    private static List<Error> LineErrors(InvoiceReissueDto dto)
    {
        var errors = new List<Error>();
        if (string.IsNullOrWhiteSpace(dto.Reason) || dto.Reason.Trim().Length > 500)
        {
            errors.Add(new Error(BillingErrors.ReasonRequired, nameof(dto.Reason)));
        }

        if (dto.Lines.Count > InvoiceReissueDto.MaxLines)
        {
            errors.Add(new Error(BillingErrors.TooManyLines, nameof(dto.Lines)));
            return errors;
        }

        for (var i = 0; i < dto.Lines.Count; i++)
        {
            var l = dto.Lines[i];
            var description = l.Description?.Trim();
            var bad = !Enum.IsDefined(l.Kind)
                || l.Quantity is < 1 or > 9999
                || l.UnitPrice < 0m || l.UnitPrice > 1_000_000m || BookingPricing.Round(l.UnitPrice) != l.UnitPrice
                || (description?.Length ?? 0) > 200
                || (l.Kind == InvoiceLineKind.Extra && string.IsNullOrEmpty(description));
            if (bad)
            {
                errors.Add(new Error(BillingErrors.LineInvalid, $"{nameof(dto.Lines)}[{i}]"));
            }
        }

        return errors;
    }

    /// <summary>The booking (tracked, version checked), its current invoice and its payment rows.</summary>
    private static async Task<(Booking? Booking, Invoice? Invoice, List<Payment>? Payments, Error? Error)> LoadAsync(
        AppDbContext db, int bookingId, byte[] rowVersion)
    {
        var booking = await db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId);
        if (booking is null)
        {
            return (null, null, null, new Error(CommonErrors.NotFound));
        }

        if (!booking.RowVersion.AsSpan().SequenceEqual(rowVersion))
        {
            return (null, null, null, new Error(CommonErrors.ConcurrencyConflict));
        }

        return (booking, await Invoicing.CurrentAsync(db, bookingId), await Invoicing.PaymentsAsync(db, bookingId), null);
    }

    /// <summary>Saves with the booking marked changed, so its RowVersion guards against a parallel payment.</summary>
    private static async Task<Result> SaveAsync(AppDbContext db, Booking booking)
    {
        db.Entry(booking).State = EntityState.Modified;
        try
        {
            await db.SaveChangesAsync();
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }
    }

    private static bool IsMoney(decimal amount) => amount > 0m && amount <= 10_000_000m && BookingPricing.Round(amount) == amount;

    private static string? Clean(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return null;
        }

        var trimmed = notes.Trim();
        return trimmed.Length <= 500 ? trimmed : trimmed[..500];
    }

    private static async Task<Dictionary<int, string>> UserNamesAsync(AppDbContext db, IEnumerable<int?> ids)
    {
        var wanted = ids.OfType<int>().Distinct().ToList();
        return wanted.Count == 0
            ? []
            : await db.Users.Where(u => wanted.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName);
    }
}
