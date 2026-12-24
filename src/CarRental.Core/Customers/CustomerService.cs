using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Demo;
using CarRental.Core.Settings;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Customers;

/// <summary>
/// Customers for staff (D15; Instructions §5): Admin, Operations and Reception view and edit,
/// Accountant views only; blacklist is Admin and Operations; renter account activation is Admin.
/// Permissions are checked here as well as in the UI (D14).
/// </summary>
public class CustomerService
{
    private static readonly string[] ViewRoles = [AppRoles.Admin, AppRoles.Operations, AppRoles.Accountant, AppRoles.Reception];
    private static readonly string[] EditRoles = [AppRoles.Admin, AppRoles.Operations, AppRoles.Reception];
    private static readonly string[] BlacklistRoles = [AppRoles.Admin, AppRoles.Operations];

    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly AttachmentService _attachments;
    private readonly UserAccountService _accounts;
    private readonly DemoMode _demoMode;

    public CustomerService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        AttachmentService attachments,
        UserAccountService accounts,
        DemoMode demoMode)
    {
        _demoMode = demoMode;
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _attachments = attachments;
        _accounts = accounts;
    }

    public bool CanEdit => EditRoles.Any(_currentUser.IsInRole);

    public bool CanBlacklist => BlacklistRoles.Any(_currentUser.IsInRole);

    public bool CanManageAccount => _currentUser.IsInRole(AppRoles.Admin);

    private bool CanView => ViewRoles.Any(_currentUser.IsInRole);

    public async Task<Result<PagedResult<CustomerListDto>>> ListAsync(CustomerFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!CanView)
        {
            return Result<PagedResult<CustomerListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var query = db.Customers.AsNoTracking();

        if (filter.BlacklistedOnly)
        {
            query = query.Where(c => c.IsBlacklisted);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var document = Customer.NormalizeDocumentNumber(term) ?? term;
            var email = Customer.NormalizeEmail(term) ?? term;
            var phone = Customer.NormalizePhone(term);
            var key = ArabicSearch.Normalize(term); // D68
            query = query.Where(c =>
                c.SearchName.Contains(key)
                || c.NormalizedEmail!.Contains(email)
                || c.NationalId!.Contains(document)
                || c.LicenseNumber!.Contains(document)
                || (phone.Length >= 3 && c.Phone.Replace(" ", string.Empty).Replace("-", string.Empty).Contains(phone)));
        }

        return await ListSort.PageAsync(query, filter.Page, c => new CustomerListDto(
                c.Id,
                c.FullName,
                c.Phone,
                c.Email,
                c.NationalId,
                c.ApplicationUserId != null,
                c.IsBlacklisted,
                c.NationalId != null && c.LicenseNumber != null && c.LicenseExpiry != null && c.DateOfBirth != null,
                c.ApplicationUser != null && !c.ApplicationUser.IsActive));
    }

    /// <summary>Sortable columns of the customers list (D69); newest created first by default (UI guidelines §5).</summary>
    public static SortMap<Customer> ListSort { get; } =
        new SortMap<Customer>(q => q.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id), q => q.ThenBy(c => c.Id))
            .Add("name", c => c.FullName)
            .Add("phone", c => c.Phone)
            .Add("email", c => c.Email)
            .Add("nationalid", c => c.NationalId);

    public async Task<Result<CustomerDetailsDto>> GetAsync(int id)
    {
        if (!CanView)
        {
            return Result<CustomerDetailsDto>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var c = await db.Customers.AsNoTracking()
            .Include(x => x.ApplicationUser)
            .SingleOrDefaultAsync(x => x.Id == id);
        if (c is null)
        {
            return Result<CustomerDetailsDto>.Failure(CommonErrors.NotFound);
        }

        var minimumAge = await MinimumAgeAsync(db);
        var form = ToForm(c);
        return new CustomerDetailsDto(
            form,
            HasAccount: c.ApplicationUserId is not null,
            AccountActive: c.ApplicationUser?.IsActive,
            c.IsBlacklisted,
            c.BlacklistReason,
            c.BlacklistedAt,
            CustomerLicense.Status(c.NationalId, c.LicenseNumber, c.LicenseExpiry, c.DateOfBirth, _clock.Today, minimumAge),
            await _attachments.ListAsync(AttachmentEntityTypes.Customer, c.Id));
    }

    /// <summary>
    /// Existing customers that collide with the form: email, national ID and license number block the
    /// save; phone only warns (D15). Used by the UI to show the existing customer.
    /// </summary>
    public async Task<Result<IReadOnlyList<CustomerMatchDto>>> FindMatchesAsync(CustomerEditDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanView)
        {
            return Result<IReadOnlyList<CustomerMatchDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var matches = await FindMatchesAsync(db, dto.Id, Customer.NormalizeEmail(dto.Email), Customer.NormalizeDocumentNumber(dto.NationalId),
            Customer.NormalizeDocumentNumber(dto.LicenseNumber), Customer.NormalizePhone(dto.Phone));
        return Result<IReadOnlyList<CustomerMatchDto>>.Success(matches);
    }

    /// <summary>
    /// Creates or updates a customer (staff). Blocks duplicate email, national ID and license number;
    /// a duplicate phone fails with <see cref="CustomerErrors.PhoneInUse"/> unless
    /// <paramref name="confirmDuplicatePhone"/> is true (the "save anyway" of the warning).
    /// </summary>
    public async Task<Result<int>> SaveAsync(CustomerEditDto dto, bool confirmDuplicatePhone = false)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!CanEdit)
        {
            return Result<int>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        Customer customer;
        if (dto.Id == 0)
        {
            customer = new Customer();
            db.Customers.Add(customer);
        }
        else
        {
            var existing = await db.Customers.SingleOrDefaultAsync(c => c.Id == dto.Id);
            if (existing is null)
            {
                return Result<int>.Failure(CommonErrors.NotFound);
            }

            customer = existing;
            db.Entry(customer).Property(c => c.RowVersion).OriginalValue = dto.RowVersion;

            if (await IsProtectedNameChangeAsync(_demoMode, customer, dto.FullName))
            {
                return Result<int>.Failure(UserErrors.DemoAccountProtected, nameof(dto.FullName));
            }
        }

        // The email of a customer with an account is its login: never changed here (D15).
        var email = customer.ApplicationUserId is null ? dto.Email : customer.Email;
        var normalizedEmail = Customer.NormalizeEmail(email);
        var nationalId = Customer.NormalizeDocumentNumber(dto.NationalId);
        var licenseNumber = Customer.NormalizeDocumentNumber(dto.LicenseNumber);
        var phone = Customer.NormalizePhone(dto.Phone);

        var dateOfBirth = DateOfBirthOrFromNationalId(dto.DateOfBirth, nationalId);
        var errors = ValidateFields(nationalId, licenseNumber, dateOfBirth, dto.PreferredLanguage, _clock.Today);
        if (errors.Count > 0)
        {
            return Result<int>.Failure(errors);
        }

        var matches = await FindMatchesAsync(db, dto.Id, normalizedEmail, nationalId, licenseNumber, phone);
        var blocking = matches.Where(m => m.Field != CustomerMatchField.Phone).ToList();
        if (blocking.Count > 0)
        {
            return Result<int>.Failure(blocking.Select(m => new Error(DuplicateCode(m.Field), m.Field.ToString())).DistinctBy(e => e.Code));
        }

        if (!confirmDuplicatePhone && matches.Any(m => m.Field == CustomerMatchField.Phone))
        {
            return Result<int>.Failure(CustomerErrors.PhoneInUse, nameof(dto.Phone));
        }

        customer.FullName = dto.FullName.Trim();
        customer.Phone = dto.Phone.Trim();
        customer.SetEmail(email);
        customer.NationalId = nationalId;
        customer.LicenseNumber = licenseNumber;
        customer.LicenseExpiry = dto.LicenseExpiry;
        customer.DateOfBirth = dateOfBirth;
        customer.PreferredLanguage = Languages.OrDefault(dto.PreferredLanguage);
        customer.Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim();

        try
        {
            await db.SaveChangesAsync();
            return customer.Id;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result<int>.Failure(CommonErrors.ConcurrencyConflict);
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex))
        {
            // Two saves raced past the duplicate check; a filtered unique index caught it.
            return Result<int>.Failure(CustomerErrors.DuplicateDocument);
        }
    }

    /// <summary>D53: the demo renter's name stays; the rest of the profile can be edited. A linked customer's email is its login.</summary>
    internal static async Task<bool> IsProtectedNameChangeAsync(DemoMode demoMode, Customer customer, string newName) =>
        customer.ApplicationUserId is not null
        && customer.FullName != newName.Trim()
        && await demoMode.IsProtectedAccountAsync(customer.Email);

    /// <summary>Soft delete with the customer's documents (D8). Blocked while linked to a login account.</summary>
    public async Task<Result> DeleteAsync(int id)
    {
        if (!CanEdit)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id);
        if (customer is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (customer.ApplicationUserId is not null)
        {
            return Result.Failure(CustomerErrors.HasAccount);
        }

        // Bookings are history: a customer with any booking is kept.
        if (await db.Bookings.AnyAsync(b => b.CustomerId == id))
        {
            return Result.Failure(CustomerErrors.HasBookings);
        }

        await AttachmentService.SoftDeleteAllAsync(db, AttachmentEntityTypes.Customer, customer.Id);
        db.Customers.Remove(customer);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    /// <summary>Admin and Operations; a reason is required when blacklisting. Never shown to the renter.</summary>
    public async Task<Result> SetBlacklistAsync(int id, bool blacklisted, string? reason)
    {
        if (!CanBlacklist)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        if (blacklisted && string.IsNullOrWhiteSpace(reason))
        {
            return Result.Failure(CustomerErrors.BlacklistReasonRequired, "Reason");
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var customer = await db.Customers.SingleOrDefaultAsync(c => c.Id == id);
        if (customer is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        customer.IsBlacklisted = blacklisted;
        customer.BlacklistReason = blacklisted ? Truncate(reason!.Trim(), 500) : null;
        customer.BlacklistedAt = blacklisted ? _clock.UtcNow : null;
        await db.SaveChangesAsync();
        return Result.Success();
    }

    /// <summary>Admin: deactivates or reactivates the renter's login (same mechanism as staff, D14).</summary>
    public async Task<Result> SetAccountActiveAsync(int customerId, bool active)
    {
        if (!CanManageAccount)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var userId = await db.Customers.Where(c => c.Id == customerId).Select(c => c.ApplicationUserId).SingleOrDefaultAsync();
        return userId is int id
            ? await _accounts.SetActiveAsync(id, active)
            : Result.Failure(CustomerErrors.NoAccount);
    }

    public async Task<Result<AttachmentDto>> UploadDocumentAsync(
        int customerId, AttachmentKind kind, string? fileName, Stream content, CancellationToken cancellationToken = default)
    {
        if (!CanEdit)
        {
            return Result<AttachmentDto>.Failure(CommonErrors.Forbidden);
        }

        await using (var db = await _contextFactory.CreateDbContextAsync(cancellationToken))
        {
            if (!await db.Customers.AnyAsync(c => c.Id == customerId, cancellationToken))
            {
                return Result<AttachmentDto>.Failure(CommonErrors.NotFound);
            }
        }

        return await _attachments.StorePrivateAsync(AttachmentEntityTypes.Customer, customerId, kind, fileName, content, cancellationToken);
    }

    public async Task<Result> DeleteDocumentAsync(int customerId, long attachmentId)
    {
        if (!CanEdit)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        return await _attachments.SoftDeleteAsync(AttachmentEntityTypes.Customer, customerId, attachmentId);
    }

    // ---------- shared with the renter's self-service ----------

    /// <summary>
    /// The typed date of birth wins; when it is empty and the ID is an Egyptian national ID, the date comes
    /// from the ID (D16). Passports have no date in the number.
    /// </summary>
    internal static DateOnly? DateOfBirthOrFromNationalId(DateOnly? typed, string? nationalId) =>
        typed ?? (EgyptianNationalId.TryGetDateOfBirth(nationalId, out var fromId) ? fromId : null);

    /// <summary>Format and date rules shared by staff and renter edits.</summary>
    internal static List<Error> ValidateFields(string? nationalId, string? licenseNumber, DateOnly? dateOfBirth, string? language, DateOnly today)
    {
        var errors = new List<Error>();
        if (nationalId is not null && !IsDocumentNumber(nationalId))
        {
            errors.Add(new Error(CustomerErrors.InvalidNationalId, nameof(CustomerEditDto.NationalId)));
        }

        if (licenseNumber is not null && !IsDocumentNumber(licenseNumber))
        {
            errors.Add(new Error(CustomerErrors.InvalidLicenseNumber, nameof(CustomerEditDto.LicenseNumber)));
        }

        if (dateOfBirth is { } dob && (dob > today || dob.Year < 1900))
        {
            errors.Add(new Error(CustomerErrors.InvalidDateOfBirth, nameof(CustomerEditDto.DateOfBirth)));
        }

        if (language is not (Languages.Arabic or Languages.English))
        {
            errors.Add(new Error(CustomerErrors.InvalidLanguage, nameof(CustomerEditDto.PreferredLanguage)));
        }

        return errors;
    }

    internal static async Task<IReadOnlyList<CustomerMatchDto>> FindMatchesAsync(
        AppDbContext db, int excludeId, string? normalizedEmail, string? nationalId, string? licenseNumber, string phone)
    {
        var matches = new List<CustomerMatchDto>();

        async Task AddAsync(IQueryable<Customer> query, CustomerMatchField field) =>
            matches.AddRange(await query
                .Where(c => c.Id != excludeId)
                .OrderBy(c => c.Id)
                .Take(5)
                .Select(c => new CustomerMatchDto(c.Id, c.FullName, c.Phone, c.Email, field))
                .ToListAsync());

        if (normalizedEmail is not null)
        {
            await AddAsync(db.Customers.Where(c => c.NormalizedEmail == normalizedEmail), CustomerMatchField.Email);
        }

        if (nationalId is not null)
        {
            await AddAsync(db.Customers.Where(c => c.NationalId == nationalId), CustomerMatchField.NationalId);
        }

        if (licenseNumber is not null)
        {
            await AddAsync(db.Customers.Where(c => c.LicenseNumber == licenseNumber), CustomerMatchField.LicenseNumber);
        }

        if (phone.Length > 0)
        {
            await AddAsync(
                db.Customers.Where(c => c.Phone.Replace(" ", string.Empty).Replace("-", string.Empty) == phone),
                CustomerMatchField.Phone);
        }

        return matches;
    }

    internal static async Task<int> MinimumAgeAsync(AppDbContext db) =>
        await db.RentalSettings.Where(s => s.Id == RentalSettings.SingletonId).Select(s => s.MinRenterAge).SingleAsync();

    /// <summary>National ID / passport and license numbers: 5 to 20 letters and digits after normalization.</summary>
    internal static bool IsDocumentNumber(string normalized) =>
        normalized.Length is >= 5 and <= 20 && normalized.All(char.IsAsciiLetterOrDigit);

    private static string DuplicateCode(CustomerMatchField field) => field switch
    {
        CustomerMatchField.Email => CustomerErrors.EmailUsedByCustomer,
        CustomerMatchField.NationalId => CustomerErrors.NationalIdInUse,
        _ => CustomerErrors.LicenseNumberInUse,
    };

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    private static CustomerEditDto ToForm(Customer c) => new()
    {
        Id = c.Id,
        FullName = c.FullName,
        Phone = c.Phone,
        Email = c.Email,
        NationalId = c.NationalId,
        LicenseNumber = c.LicenseNumber,
        LicenseExpiry = c.LicenseExpiry,
        DateOfBirth = c.DateOfBirth,
        PreferredLanguage = c.PreferredLanguage,
        Notes = c.Notes,
        RowVersion = c.RowVersion,
    };
}
