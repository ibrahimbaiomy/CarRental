using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Demo;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Customers;

public static class CustomerErrors
{
    /// <summary>A customer with this email is already linked to another account.</summary>
    public const string EmailInUse = "Customers.EmailInUse";

    // Staff create/edit (D15): blocking duplicates show the existing customer; phone only warns.
    public const string EmailUsedByCustomer = "Customers.EmailUsedByCustomer";
    public const string NationalIdInUse = "Customers.NationalIdInUse";
    public const string LicenseNumberInUse = "Customers.LicenseNumberInUse";
    public const string PhoneInUse = "Customers.PhoneInUse";

    /// <summary>A unique index caught a duplicate that slipped past the checks (race).</summary>
    public const string DuplicateDocument = "Customers.DuplicateDocument";

    /// <summary>Renter edit: the number belongs to another customer; generic text with "please contact us".</summary>
    public const string DuplicateDocumentContactUs = "Customers.DuplicateDocumentContactUs";

    public const string InvalidNationalId = "Customers.InvalidNationalId";
    public const string InvalidLicenseNumber = "Customers.InvalidLicenseNumber";
    public const string InvalidDateOfBirth = "Customers.InvalidDateOfBirth";
    public const string InvalidLanguage = "Customers.InvalidLanguage";
    public const string HasAccount = "Customers.HasAccount";
    public const string HasBookings = "Customers.HasBookings";
    public const string NoAccount = "Customers.NoAccount";
    public const string BlacklistReasonRequired = "Customers.BlacklistReasonRequired";
}

/// <summary>
/// Renter self-registration (D15): creates the account (role Customer) and links an existing
/// unlinked customer with the same normalized email, or creates a new customer, in one transaction.
/// In demo mode the account is confirmed at once (D53); the confirmation email is written all the same.
/// </summary>
public class CustomerRegistrationService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AccountEmailService _accountEmails;
    private readonly DemoMode _demoMode;

    public CustomerRegistrationService(IServiceScopeFactory scopeFactory, AccountEmailService accountEmails, DemoMode demoMode)
    {
        _demoMode = demoMode;
        _scopeFactory = scopeFactory;
        _accountEmails = accountEmails;
    }

    /// <param name="preferredLanguage">Language of the page the renter registered on ("ar"/"en").</param>
    public async Task<Result<RegistrationResultDto>> RegisterAsync(RegisterCustomerDto dto, string preferredLanguage)
    {
        ArgumentNullException.ThrowIfNull(dto);

        // D53: the demo's emails go to a test inbox, so a visitor could never open the link.
        var demo = await _demoMode.IsActiveAsync();

        // D46(g): Identity and business rows share the scope's context, so one transaction covers both.
        await using var scope = _scopeFactory.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var email = dto.Email.Trim();
        var normalizedEmail = Customer.NormalizeEmail(email);

        await using var transaction = await db.Database.BeginTransactionAsync();

        var sameEmail = await db.Customers
            .Where(c => c.NormalizedEmail == normalizedEmail)
            .OrderBy(c => c.Id)
            .ToListAsync();

        if (sameEmail.Any(c => c.ApplicationUserId is not null))
        {
            return Result<RegistrationResultDto>.Failure(CustomerErrors.EmailInUse, nameof(dto.Email));
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = dto.FullName.Trim(),
            PhoneNumber = dto.Phone.Trim(),
            IsActive = true,
            EmailConfirmed = demo,
        };

        var created = await userManager.CreateAsync(user, dto.Password);
        if (!created.Succeeded)
        {
            return Result<RegistrationResultDto>.FromFailure(created.ToResult());
        }

        var role = await userManager.AddToRoleAsync(user, AppRoles.Customer);
        if (!role.Succeeded)
        {
            return Result<RegistrationResultDto>.FromFailure(role.ToResult());
        }

        var customer = sameEmail.FirstOrDefault();
        var linked = customer is not null;
        if (customer is null)
        {
            customer = new Customer
            {
                FullName = dto.FullName.Trim(),
                Phone = dto.Phone.Trim(),
                PreferredLanguage = Languages.OrDefault(preferredLanguage),
            };
            customer.SetEmail(email);
            db.Customers.Add(customer);
        }
        else
        {
            // D15: staff-entered data wins; registration only fills empty fields.
            if (string.IsNullOrWhiteSpace(customer.FullName))
            {
                customer.FullName = dto.FullName.Trim();
            }

            if (string.IsNullOrWhiteSpace(customer.Phone))
            {
                customer.Phone = dto.Phone.Trim();
            }
        }

        customer.ApplicationUserId = user.Id;

        // Confirmation email goes into the outbox in the same transaction (D33), in the customer's language.
        await _accountEmails.EnqueueEmailConfirmationAsync(db, userManager, user, preferredLanguage, customer.PreferredLanguage);

        await db.SaveChangesAsync();

        await transaction.CommitAsync();

        return new RegistrationResultDto(user.Id, customer.Id, linked);
    }
}
