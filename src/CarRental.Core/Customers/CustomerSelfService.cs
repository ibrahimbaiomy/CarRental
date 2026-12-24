using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Common.Validation;
using CarRental.Core.Data;
using CarRental.Core.Demo;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Customers;

/// <summary>The renter's own profile form (license data is completed here, D15, D16).</summary>
public class MyProfileDto
{
    [RequiredField]
    [TextLength(200)]
    public string FullName { get; set; } = string.Empty;

    [RequiredField]
    [PhoneField]
    public string Phone { get; set; } = string.Empty;

    [RequiredField]
    public string PreferredLanguage { get; set; } = Languages.Arabic;

    [TextLength(30)]
    public string? NationalId { get; set; }

    [TextLength(30)]
    public string? LicenseNumber { get; set; }

    public DateOnly? LicenseExpiry { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>Profile page data. Never contains staff-only fields (blacklist, notes).</summary>
public sealed record MyProfileViewDto(
    MyProfileDto Form,
    string? Email,
    LicenseStatusDto License,
    IReadOnlyList<AttachmentDto> Documents);

/// <summary>
/// Renter self-service. Every method resolves the customer from the signed-in user inside the
/// service, never from a parameter (D14, D48), so a renter can only reach their own record and
/// documents. Email (the login), notes and blacklist are not editable here.
/// </summary>
public class CustomerSelfService
{
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly AttachmentService _attachments;
    private readonly DemoMode _demoMode;

    public CustomerSelfService(
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        AttachmentService attachments,
        DemoMode demoMode)
    {
        _demoMode = demoMode;
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _attachments = attachments;
    }

    public async Task<Result<MyProfileViewDto>> GetAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var customer = await OwnCustomerAsync(db, tracked: false);
        if (customer.IsFailure)
        {
            return Result<MyProfileViewDto>.FromFailure(customer);
        }

        var c = customer.Value;
        var minimumAge = await CustomerService.MinimumAgeAsync(db);
        return new MyProfileViewDto(
            new MyProfileDto
            {
                FullName = c.FullName,
                Phone = c.Phone,
                PreferredLanguage = c.PreferredLanguage,
                NationalId = c.NationalId,
                LicenseNumber = c.LicenseNumber,
                LicenseExpiry = c.LicenseExpiry,
                DateOfBirth = c.DateOfBirth,
                RowVersion = c.RowVersion,
            },
            c.Email,
            CustomerLicense.Status(c.NationalId, c.LicenseNumber, c.LicenseExpiry, c.DateOfBirth, _clock.Today, minimumAge),
            await _attachments.ListAsync(AttachmentEntityTypes.Customer, c.Id));
    }

    /// <summary>
    /// Saves the renter's own data. A national ID or license number that belongs to another customer is
    /// rejected with a generic message asking them to contact the company (the other customer is never
    /// revealed).
    /// </summary>
    public async Task<Result> UpdateAsync(MyProfileDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        await using var db = await _contextFactory.CreateDbContextAsync();
        var customer = await OwnCustomerAsync(db, tracked: true);
        if (customer.IsFailure)
        {
            return customer;
        }

        var c = customer.Value;
        db.Entry(c).Property(x => x.RowVersion).OriginalValue = dto.RowVersion;

        if (await CustomerService.IsProtectedNameChangeAsync(_demoMode, c, dto.FullName))
        {
            return Result.Failure(UserErrors.DemoAccountProtected, nameof(dto.FullName));
        }

        var nationalId = Customer.NormalizeDocumentNumber(dto.NationalId);
        var licenseNumber = Customer.NormalizeDocumentNumber(dto.LicenseNumber);
        var dateOfBirth = CustomerService.DateOfBirthOrFromNationalId(dto.DateOfBirth, nationalId);
        var errors = CustomerService.ValidateFields(nationalId, licenseNumber, dateOfBirth, dto.PreferredLanguage, _clock.Today);
        if (errors.Count > 0)
        {
            return Result.Failure(errors);
        }

        var matches = await CustomerService.FindMatchesAsync(db, c.Id, normalizedEmail: null, nationalId, licenseNumber, phone: string.Empty);
        if (matches.Count > 0)
        {
            return Result.Failure(CustomerErrors.DuplicateDocumentContactUs);
        }

        c.FullName = dto.FullName.Trim();
        c.Phone = dto.Phone.Trim();
        c.PreferredLanguage = Languages.OrDefault(dto.PreferredLanguage);
        c.NationalId = nationalId;
        c.LicenseNumber = licenseNumber;
        c.LicenseExpiry = dto.LicenseExpiry;
        c.DateOfBirth = dateOfBirth;

        try
        {
            await db.SaveChangesAsync();
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }
        catch (DbUpdateException ex) when (SqlErrors.IsUniqueViolation(ex))
        {
            return Result.Failure(CustomerErrors.DuplicateDocumentContactUs);
        }
    }

    public async Task<Result<AttachmentDto>> UploadDocumentAsync(
        AttachmentKind kind, string? fileName, Stream content, CancellationToken cancellationToken = default)
    {
        var customerId = await OwnCustomerIdAsync();
        return customerId.IsFailure
            ? Result<AttachmentDto>.FromFailure(customerId)
            : await _attachments.StorePrivateAsync(AttachmentEntityTypes.Customer, customerId.Value, kind, fileName, content, cancellationToken);
    }

    /// <summary>Soft deletes one of the renter's own documents; another customer's document is "not found".</summary>
    public async Task<Result> DeleteDocumentAsync(long attachmentId)
    {
        var customerId = await OwnCustomerIdAsync();
        return customerId.IsFailure
            ? customerId
            : await _attachments.SoftDeleteAsync(AttachmentEntityTypes.Customer, customerId.Value, attachmentId);
    }

    private async Task<Result<int>> OwnCustomerIdAsync()
    {
        await using var db = await _contextFactory.CreateDbContextAsync();
        var customer = await OwnCustomerAsync(db, tracked: false);
        return customer.IsFailure ? Result<int>.FromFailure(customer) : customer.Value.Id;
    }

    /// <summary>The customer linked to the signed-in renter (D14).</summary>
    private async Task<Result<Customer>> OwnCustomerAsync(AppDbContext db, bool tracked)
    {
        if (!_currentUser.IsInRole(AppRoles.Customer) || _currentUser.UserId is not int userId)
        {
            return Result<Customer>.Failure(CommonErrors.Forbidden);
        }

        var query = tracked ? db.Customers : db.Customers.AsNoTracking();
        var customer = await query.SingleOrDefaultAsync(c => c.ApplicationUserId == userId);
        return customer is null ? Result<Customer>.Failure(CommonErrors.NotFound) : customer;
    }
}
