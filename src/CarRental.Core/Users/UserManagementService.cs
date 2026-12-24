using System.Globalization;
using CarRental.Core.Common;
using CarRental.Core.Data;
using CarRental.Core.Demo;
using CarRental.Core.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Users;

public static class StaffErrors
{
    public const string InvalidRole = "Users.InvalidRole";
    public const string CannotChangeOwnAdminRole = "Users.CannotChangeOwnAdminRole";
    public const string LastActiveAdmin = "Users.LastActiveAdmin";
    public const string NotStaff = "Users.NotStaff";
}

/// <summary>
/// Staff user management (D14), Admin only (checked here as well as in the UI). One role per staff
/// user. New staff get a confirmed email and no password, plus an invitation email with a
/// set-password link; the admin never handles passwords. Identity calls run in a scope per
/// operation (D46g).
/// </summary>
public class UserManagementService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDbContextFactory<AppDbContext> _contextFactory;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly NotificationOutbox _outbox;
    private readonly IAccountLinkBuilder _links;
    private readonly AccountEmailService _accountEmails;
    private readonly DemoMode _demoMode;

    public UserManagementService(
        IServiceScopeFactory scopeFactory,
        IDbContextFactory<AppDbContext> contextFactory,
        ICurrentUser currentUser,
        IClock clock,
        NotificationOutbox outbox,
        IAccountLinkBuilder links,
        AccountEmailService accountEmails,
        DemoMode demoMode)
    {
        _demoMode = demoMode;
        _scopeFactory = scopeFactory;
        _contextFactory = contextFactory;
        _currentUser = currentUser;
        _clock = clock;
        _outbox = outbox;
        _links = links;
        _accountEmails = accountEmails;
    }

    private bool IsAdmin => _currentUser.IsInRole(AppRoles.Admin);

    public async Task<Result<PagedResult<StaffListDto>>> ListStaffAsync(StaffFilterDto filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!IsAdmin)
        {
            return Result<PagedResult<StaffListDto>>.Failure(CommonErrors.Forbidden);
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        var now = _clock.UtcNow;
        var staffRoles = AppRoles.Staff.ToList();

        var query =
            from u in db.Users.AsNoTracking()
            join ur in db.UserRoles on u.Id equals ur.UserId
            join r in db.Roles on ur.RoleId equals r.Id
            where staffRoles.Contains(r.Name!)
            select new { User = u, Role = r.Name! };

        if (!filter.IncludeInactive)
        {
            query = query.Where(x => x.User.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            var key = ArabicSearch.Normalize(term); // D68
            query = query.Where(x => x.User.SearchName.Contains(key) || x.User.Email!.Contains(term));
        }

        // Sortable columns (D69); newest first by default (UI guidelines §5): Identity users have no CreatedAt, and
        // their id follows creation order.
        var sort = SortMap.For(query, q => q.OrderByDescending(x => x.User.Id), q => q.ThenBy(x => x.User.Id))
            .Add("name", x => x.User.FullName)
            .Add("email", x => x.User.Email)
            .Add("role", x => x.Role)
            .Add("status", x => x.User.IsActive);
        return await sort.PageAsync(query, filter.Page, x => new StaffListDto(
                x.User.Id,
                x.User.FullName,
                x.User.Email!,
                x.Role,
                x.User.IsActive,
                x.User.LockoutEnd != null && x.User.LockoutEnd > now,
                x.User.PasswordHash != null));
    }

    public async Task<Result<StaffEditDto>> GetStaffAsync(int userId)
    {
        if (!IsAdmin)
        {
            return Result<StaffEditDto>.Failure(CommonErrors.Forbidden);
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId.ToString(CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Result<StaffEditDto>.Failure(CommonErrors.NotFound);
        }

        var role = (await users.GetRolesAsync(user)).FirstOrDefault(r => AppRoles.Staff.Contains(r));
        if (role is null)
        {
            return Result<StaffEditDto>.Failure(StaffErrors.NotStaff);
        }

        return new StaffEditDto
        {
            Id = user.Id,
            FullName = user.FullName,
            Email = user.Email!,
            Role = role,
            IsActive = user.IsActive,
            IsLockedOut = user.LockoutEnd > _clock.UtcNow,
            HasPassword = user.PasswordHash is not null,
            ConcurrencyStamp = user.ConcurrencyStamp,
        };
    }

    /// <summary>Creates a staff account (confirmed email, no password) and queues the invitation in the same transaction.</summary>
    /// <param name="pageLanguage">The admin's page language, used for the invitation (staff have no saved language, D14).</param>
    public async Task<Result<int>> CreateStaffAsync(StaffCreateDto dto, string pageLanguage)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!IsAdmin)
        {
            return Result<int>.Failure(CommonErrors.Forbidden);
        }

        if (!AppRoles.Staff.Contains(dto.Role))
        {
            return Result<int>.Failure(StaffErrors.InvalidRole, nameof(dto.Role));
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();

        var email = dto.Email.Trim();
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = dto.FullName.Trim(),
            EmailConfirmed = true,
            IsActive = true,
        };

        var created = await users.CreateAsync(user);
        if (!created.Succeeded)
        {
            return Result<int>.FromFailure(created.ToResult());
        }

        var role = await users.AddToRoleAsync(user, dto.Role);
        if (!role.Succeeded)
        {
            return Result<int>.FromFailure(role.ToResult());
        }

        var token = await users.GeneratePasswordResetTokenAsync(user);
        await _outbox.EnqueueEmailAsync(
            db,
            NotificationTemplateKeys.StaffInvite,
            pageLanguage,
            email,
            new Dictionary<string, string>
            {
                ["FullName"] = user.FullName,
                ["Link"] = _links.PasswordReset(AccountTokens.Encode(token)),
            },
            relatedEntityType: nameof(ApplicationUser),
            relatedEntityId: user.Id);
        await db.SaveChangesAsync();

        await transaction.CommitAsync();
        return user.Id;
    }

    /// <summary>Updates name and role. A role change updates the security stamp (sessions refresh within a minute).</summary>
    public async Task<Result> UpdateStaffAsync(StaffEditDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (!IsAdmin)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        if (!AppRoles.Staff.Contains(dto.Role))
        {
            return Result.Failure(StaffErrors.InvalidRole, nameof(dto.Role));
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(dto.Id.ToString(CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        var currentRoles = await users.GetRolesAsync(user);
        var currentRole = currentRoles.FirstOrDefault(r => AppRoles.Staff.Contains(r));
        if (currentRole is null)
        {
            return Result.Failure(StaffErrors.NotStaff);
        }

        var roleChanged = currentRole != dto.Role;
        var nameChanged = user.FullName != dto.FullName.Trim();
        if ((roleChanged || nameChanged) && await _demoMode.IsProtectedAccountAsync(user.Email))
        {
            return Result.Failure(UserErrors.DemoAccountProtected, roleChanged ? nameof(dto.Role) : nameof(dto.FullName));
        }

        if (roleChanged && currentRole == AppRoles.Admin)
        {
            if (user.Id == _currentUser.UserId)
            {
                return Result.Failure(StaffErrors.CannotChangeOwnAdminRole, nameof(dto.Role));
            }

            if (user.IsActive && await CountActiveAdminsAsync(users) <= 1)
            {
                return Result.Failure(StaffErrors.LastActiveAdmin, nameof(dto.Role));
            }
        }

        // D46(e): the user was just loaded in this scope, so its stamp is the current one. A form
        // opened before another change carries an older stamp and is rejected.
        if (!string.Equals(user.ConcurrencyStamp, dto.ConcurrencyStamp, StringComparison.Ordinal))
        {
            return Result.Failure(CommonErrors.ConcurrencyConflict);
        }

        user.FullName = dto.FullName.Trim();
        var updated = await users.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            return updated.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))
                ? Result.Failure(CommonErrors.ConcurrencyConflict)
                : updated.ToResult();
        }

        if (roleChanged)
        {
            var removed = await users.RemoveFromRolesAsync(user, currentRoles.Where(r => AppRoles.Staff.Contains(r)));
            if (!removed.Succeeded)
            {
                return removed.ToResult();
            }

            var added = await users.AddToRoleAsync(user, dto.Role);
            if (!added.Succeeded)
            {
                return added.ToResult();
            }

            // D14: open sessions pick up the new role at the next revalidation.
            return (await users.UpdateSecurityStampAsync(user)).ToResult();
        }

        return Result.Success();
    }

    /// <summary>
    /// Sends the set-password email again: the invitation while no password exists, else the normal
    /// reset email (D14). In the admin's page language.
    /// </summary>
    public async Task<Result> SendPasswordEmailAsync(int userId, string pageLanguage)
    {
        if (!IsAdmin)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await users.FindByIdAsync(userId.ToString(CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        if (!user.IsActive)
        {
            return Result.Failure(UserErrors.InactiveUser);
        }

        if (user.PasswordHash is not null)
        {
            return await _accountEmails.SendPasswordResetAsync(new EmailOnlyDto { Email = user.Email! }, pageLanguage);
        }

        var token = await users.GeneratePasswordResetTokenAsync(user);
        await _outbox.EnqueueEmailAsync(
            db,
            NotificationTemplateKeys.StaffInvite,
            pageLanguage,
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

    /// <summary>Clears a lockout after repeated failed sign-ins (D18).</summary>
    public async Task<Result> UnlockAsync(int userId)
    {
        if (!IsAdmin)
        {
            return Result.Failure(CommonErrors.Forbidden);
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId.ToString(CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Result.Failure(CommonErrors.NotFound);
        }

        var unlocked = await users.SetLockoutEndDateAsync(user, null);
        if (!unlocked.Succeeded)
        {
            return unlocked.ToResult();
        }

        return (await users.ResetAccessFailedCountAsync(user)).ToResult();
    }

    internal static async Task<int> CountActiveAdminsAsync(UserManager<ApplicationUser> users) =>
        (await users.GetUsersInRoleAsync(AppRoles.Admin)).Count(u => u.IsActive);
}
