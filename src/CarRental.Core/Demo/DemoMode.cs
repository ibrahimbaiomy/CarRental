using CarRental.Core.Data;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CarRental.Core.Demo;

/// <summary>
/// Whether this deployment is the public demo (D53): <c>Demo:Seed</c> is on <b>and</b> the demo seed filled this
/// database. Both are needed, so the flag alone never relaxes a rule on a client's database.
/// </summary>
public class DemoMode
{
    private readonly IConfiguration _configuration;
    private readonly IDbContextFactory<AppDbContext> _contextFactory;

    public DemoMode(IConfiguration configuration, IDbContextFactory<AppDbContext> contextFactory)
    {
        _configuration = configuration;
        _contextFactory = contextFactory;
    }

    /// <summary>
    /// True for the seeded accounts every visitor shares, on the demo only: their password, email, role and two-factor
    /// settings cannot change and they cannot be deactivated, or one visitor would lock out the next (D53). Any new
    /// service method that changes one of these must check this first.
    /// </summary>
    public async Task<bool> IsProtectedAccountAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return DemoCatalog.AccountEmails.Contains(user.Email ?? string.Empty) && await IsActiveAsync();
    }

    public async Task<bool> IsActiveAsync()
    {
        if (!DemoSeeder.IsEnabled(_configuration))
        {
            return false;
        }

        await using var db = await _contextFactory.CreateDbContextAsync();
        return await DemoSeeder.IsDemoDatabaseAsync(db);
    }
}
