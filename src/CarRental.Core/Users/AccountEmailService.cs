using System.Globalization;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Data;
using CarRental.Core.Demo;
using CarRental.Core.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Users;

public static class AccountErrors
{
    /// <summary>Confirmation or reset link is malformed, expired or already used.</summary>
    public const string InvalidLink = "Account.InvalidLink";
}

/// <summary>What opening a valid confirmation link did.</summary>
public enum EmailConfirmationOutcome
{
    Confirmed,

    /// <summary>The account was confirmed before: the link was opened again, or the demo confirmed it at registration (D53).</summary>
    AlreadyConfirmed,
}

/// <summary>
/// Email confirmation and password reset (D15). Emails go through the outbox (D33); the language is
/// chosen when the row is written: the linked customer's PreferredLanguage, else the caller's page
/// language (staff). Results never reveal whether an email has an account, except the demo's shared accounts, which are
/// public anyway (D53).
/// </summary>
public class AccountEmailService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly NotificationOutbox _outbox;
    private readonly IAccountLinkBuilder _links;
    private readonly DemoMode _demoMode;

    public AccountEmailService(IServiceScopeFactory scopeFactory, NotificationOutbox outbox, IAccountLinkBuilder links, DemoMode demoMode)
    {
        _demoMode = demoMode;
        _scopeFactory = scopeFactory;
        _outbox = outbox;
        _links = links;
    }

    /// <summary>Resend confirmation: queues an email only for an existing, active, unconfirmed account.</summary>
    public async Task<Result> ResendEmailConfirmationAsync(EmailOnlyDto dto, string pageLanguage)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = await userManager.FindByEmailAsync(dto.Email.Trim());
        if (user is null || user.EmailConfirmed || !user.IsActive)
        {
            return Result.Success();
        }

        await EnqueueEmailConfirmationAsync(db, userManager, user, pageLanguage);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    /// <summary>Forgot password: queues a reset email only for an existing, active, confirmed account.</summary>
    public async Task<Result> SendPasswordResetAsync(EmailOnlyDto dto, string pageLanguage)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = await userManager.FindByEmailAsync(dto.Email.Trim());
        if (user is null || !user.EmailConfirmed || !user.IsActive)
        {
            return Result.Success();
        }

        if (await _demoMode.IsProtectedAccountAsync(user.Email))
        {
            return Result.Failure(UserErrors.DemoAccountProtected);
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var language = await ChooseLanguageAsync(db, user.Id, pageLanguage);
        await _outbox.EnqueueEmailAsync(
            db,
            NotificationTemplateKeys.ResetPassword,
            language,
            user.Email!,
            new Dictionary<string, string>
            {
                ["FullName"] = user.FullName,
                ["Link"] = _links.PasswordReset(AccountTokens.Encode(token)),
            },
            relatedEntityType: nameof(ApplicationUser),
            relatedEntityId: user.Id);
        await db.SaveChangesAsync();
        return Result.Success();
    }

    /// <summary>
    /// Confirms the account. A link that is not valid fails the same way whether or not the account is confirmed, so
    /// guessing user ids reveals nothing.
    /// </summary>
    public async Task<Result<EmailConfirmationOutcome>> ConfirmEmailAsync(int userId, string? code)
    {
        var token = AccountTokens.TryDecode(code);
        if (token is null)
        {
            return Result<EmailConfirmationOutcome>.Failure(AccountErrors.InvalidLink);
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByIdAsync(userId.ToString(CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Result<EmailConfirmationOutcome>.Failure(AccountErrors.InvalidLink);
        }

        var before = user.EmailConfirmed;
        var result = await userManager.ConfirmEmailAsync(user, token);
        if (!result.Succeeded)
        {
            return Result<EmailConfirmationOutcome>.Failure(AccountErrors.InvalidLink);
        }

        return before ? EmailConfirmationOutcome.AlreadyConfirmed : EmailConfirmationOutcome.Confirmed;
    }

    /// <summary>Resets the password. An unknown email returns success (does not reveal accounts).</summary>
    public async Task<Result> ResetPasswordAsync(ResetPasswordDto dto)
    {
        var token = AccountTokens.TryDecode(dto.Code);
        if (token is null)
        {
            return Result.Failure(AccountErrors.InvalidLink);
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(dto.Email.Trim());
        if (user is null)
        {
            return Result.Success();
        }

        if (await _demoMode.IsProtectedAccountAsync(user.Email))
        {
            return Result.Failure(UserErrors.DemoAccountProtected);
        }

        var result = await userManager.ResetPasswordAsync(user, token, dto.Password);
        if (result.Succeeded)
        {
            return Result.Success();
        }

        return result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken))
            ? Result.Failure(AccountErrors.InvalidLink)
            : result.ToResult();
    }

    /// <summary>
    /// Adds the confirmation email to <paramref name="db"/> without saving, so registration commits it
    /// with the account (D33).
    /// </summary>
    internal async Task EnqueueEmailConfirmationAsync(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        ApplicationUser user,
        string pageLanguage,
        string? knownLanguage = null)
    {
        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        var language = knownLanguage ?? await ChooseLanguageAsync(db, user.Id, pageLanguage);

        await _outbox.EnqueueEmailAsync(
            db,
            NotificationTemplateKeys.ConfirmEmail,
            language,
            user.Email!,
            new Dictionary<string, string>
            {
                ["FullName"] = user.FullName,
                ["Link"] = _links.EmailConfirmation(user.Id, AccountTokens.Encode(token)),
            },
            relatedEntityType: nameof(ApplicationUser),
            relatedEntityId: user.Id);
    }

    private static async Task<string> ChooseLanguageAsync(AppDbContext db, int userId, string pageLanguage)
    {
        var customerLanguage = await db.Customers
            .Where(c => c.ApplicationUserId == userId)
            .Select(c => c.PreferredLanguage)
            .FirstOrDefaultAsync();

        return Languages.OrDefault(customerLanguage ?? pageLanguage);
    }
}
