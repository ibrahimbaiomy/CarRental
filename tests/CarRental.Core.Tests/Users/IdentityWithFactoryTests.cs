using CarRental.Core.Data;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Users;

/// <summary>D46(d): Identity stores and the DbContext factory work together.</summary>
public class IdentityWithFactoryTests : IClassFixture<CoreServicesFixture>
{
    private readonly CoreServicesFixture _fixture;

    public IdentityWithFactoryTests(CoreServicesFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task User_created_by_UserManager_is_visible_through_the_factory()
    {
        await using var scope = _fixture.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        Assert.True((await roleManager.CreateAsync(new ApplicationRole("FactoryRole"))).Succeeded);
        var user = new ApplicationUser { UserName = "factory@test.local", Email = "factory@test.local", FullName = "Factory User" };
        var result = await userManager.CreateAsync(user, "Passw0rdX");
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Code)));
        Assert.True((await userManager.AddToRoleAsync(user, "FactoryRole")).Succeeded);

        await using var db = await _fixture.CreateDbContextAsync();
        var stored = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        Assert.Equal("Factory User", stored.FullName);
        Assert.True(stored.IsActive);
        Assert.True(await db.UserRoles.AnyAsync(ur => ur.UserId == user.Id));
    }

    [Fact]
    public async Task Identity_store_context_is_a_different_instance_from_factory_contexts()
    {
        await using var scope = _fixture.CreateScope();
        var scoped = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();

        await using var fromFactory = await factory.CreateDbContextAsync();

        Assert.NotSame(scoped, fromFactory);
    }

    [Fact]
    public async Task Password_policy_rejects_weak_passwords()
    {
        await using var scope = _fixture.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var result = await userManager.CreateAsync(
            new ApplicationUser { UserName = "weak@test.local", Email = "weak@test.local", FullName = "Weak" },
            "short");

        Assert.False(result.Succeeded);
    }
}
