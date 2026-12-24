using CarRental.Core.Data;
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
