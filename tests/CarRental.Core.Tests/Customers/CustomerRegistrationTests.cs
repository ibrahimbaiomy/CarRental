using CarRental.Core.Customers;
using CarRental.Core.Data.Seed;
using CarRental.Core.Notifications;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Customers;

public sealed class RegistrationFixture : IAsyncLifetime
{
    public CoreServicesFixture Core { get; } = new();

    public async Task InitializeAsync()
    {
        await Core.InitializeAsync();
        await using var scope = Core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IdentitySeeder>().SeedAsync(isDevelopment: false);
        await scope.ServiceProvider.GetRequiredService<NotificationTemplateSeeder>().SeedAsync();
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

public class CustomerRegistrationTests : IClassFixture<RegistrationFixture>
{
    private readonly CoreServicesFixture _core;

    public CustomerRegistrationTests(RegistrationFixture fixture)
    {
        _core = fixture.Core;
    }

    [Fact]
    public async Task New_email_creates_account_and_customer_together()
    {
        var result = await RegisterAsync(Dto("new.renter@test.local", "New Renter", "01000000001"), "en");

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.LinkedExistingCustomer);

        await using var db = await _core.CreateDbContextAsync();
        var customer = await db.Customers.SingleAsync(c => c.Id == result.Value.CustomerId);
        Assert.Equal(result.Value.UserId, customer.ApplicationUserId);
        Assert.Equal("new.renter@test.local", customer.Email);
        Assert.Equal("NEW.RENTER@TEST.LOCAL", customer.NormalizedEmail);
        Assert.Equal("New Renter", customer.FullName);
        Assert.Equal("01000000001", customer.Phone);
        Assert.Equal("en", customer.PreferredLanguage);
        Assert.Null(customer.LicenseNumber);

        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(result.Value.UserId.ToString());
        Assert.True(await users.IsInRoleAsync(user!, AppRoles.Customer));
        Assert.False(user!.EmailConfirmed);
    }

    [Fact]
    public async Task Existing_unlinked_customer_with_same_normalized_email_is_linked_and_keeps_staff_data()
    {
        int staffCustomerId;
        await using (var db = await _core.CreateDbContextAsync())
        {
            var staffCustomer = new Customer { FullName = "Staff Entered Name", Phone = "01111111111", PreferredLanguage = "ar" };
            staffCustomer.SetEmail("Walk.In@Test.Local");
            db.Customers.Add(staffCustomer);
            await db.SaveChangesAsync();
            staffCustomerId = staffCustomer.Id;
        }

        var result = await RegisterAsync(Dto("  walk.in@test.local ", "Typed Name", "01222222222"), "en");

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.LinkedExistingCustomer);
        Assert.Equal(staffCustomerId, result.Value.CustomerId);

        await using (var db = await _core.CreateDbContextAsync())
        {
            var customers = await db.Customers.Where(c => c.NormalizedEmail == "WALK.IN@TEST.LOCAL").ToListAsync();
            var customer = Assert.Single(customers);
            Assert.Equal(result.Value.UserId, customer.ApplicationUserId);
            Assert.Equal("Staff Entered Name", customer.FullName);
            Assert.Equal("01111111111", customer.Phone);
            Assert.Equal("ar", customer.PreferredLanguage);
        }
    }

    [Fact]
    public async Task Soft_deleted_customer_with_same_email_is_not_linked()
    {
        await using (var db = await _core.CreateDbContextAsync())
        {
            var old = new Customer { FullName = "Old", Phone = "01333333333" };
            old.SetEmail("deleted.customer@test.local");
            db.Customers.Add(old);
            await db.SaveChangesAsync();
            db.Customers.Remove(old);
            await db.SaveChangesAsync();
        }

        var result = await RegisterAsync(Dto("deleted.customer@test.local", "Fresh", "01444444444"), "ar");

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.LinkedExistingCustomer);
    }

    [Fact]
    public async Task Duplicate_account_email_fails_and_creates_no_customer()
    {
        Assert.True((await RegisterAsync(Dto("dup@test.local", "First", "01555555555"), "ar")).IsSuccess);

        var second = await RegisterAsync(Dto("DUP@test.local", "Second", "01666666666"), "ar");

        Assert.True(second.IsFailure);
        await using var db = await _core.CreateDbContextAsync();
        Assert.Equal(1, await db.Customers.CountAsync(c => c.NormalizedEmail == "DUP@TEST.LOCAL"));
    }

    [Fact]
    public async Task Weak_password_fails_and_leaves_nothing_behind()
    {
        var dto = Dto("weak.pass@test.local", "Weak", "01777777777");
        dto.Password = dto.ConfirmPassword = "password";

        var result = await RegisterAsync(dto, "ar");

        Assert.True(result.IsFailure);
        Assert.All(result.Errors, e => Assert.StartsWith("Identity.", e.Code));
        await using var db = await _core.CreateDbContextAsync();
        Assert.False(await db.Users.AnyAsync(u => u.NormalizedEmail == "WEAK.PASS@TEST.LOCAL"));
        Assert.False(await db.Customers.AnyAsync(c => c.NormalizedEmail == "WEAK.PASS@TEST.LOCAL"));
    }

    [Fact]
    public async Task Email_of_customer_linked_to_another_account_is_rejected_without_creating_the_account()
    {
        // A customer keeps email X while its account later moved to email Y.
        var first = await RegisterAsync(Dto("moved@test.local", "Moved", "01888888888"), "ar");
        await using (var scope = _core.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(first.Value.UserId.ToString());
            await users.SetEmailAsync(user!, "moved.elsewhere@test.local");
            await users.SetUserNameAsync(user!, "moved.elsewhere@test.local");
        }

        var result = await RegisterAsync(Dto("moved@test.local", "Someone", "01999999999"), "ar");

        Assert.Equal(CustomerErrors.EmailInUse, result.Errors.Single().Code);
        await using var db = await _core.CreateDbContextAsync();
        Assert.False(await db.Users.AnyAsync(u => u.NormalizedEmail == "MOVED@TEST.LOCAL"));
    }

    [Fact]
    public async Task Registration_queues_the_confirmation_email_in_the_customer_language()
    {
        var result = await RegisterAsync(Dto("outbox.reg@test.local", "Outbox Renter", "01020304050"), "en");

        await using var db = await _core.CreateDbContextAsync();
        var row = await db.Notifications.SingleAsync(n => n.RelatedEntityId == result.Value.UserId);
        Assert.Equal(NotificationTemplateKeys.ConfirmEmail, row.TemplateKey);
        Assert.Equal("en", row.Language);
        Assert.Equal("outbox.reg@test.local", row.Recipient);
        Assert.Contains($"userId={result.Value.UserId}&amp;code=", row.Body);
    }

    [Fact]
    public async Task Linked_customer_gets_the_confirmation_in_their_saved_language()
    {
        await using (var db = await _core.CreateDbContextAsync())
        {
            var staffCustomer = new Customer { FullName = "Arabic Customer", Phone = "01098765432", PreferredLanguage = "ar" };
            staffCustomer.SetEmail("arabic.linked@test.local");
            db.Customers.Add(staffCustomer);
            await db.SaveChangesAsync();
        }

        var result = await RegisterAsync(Dto("arabic.linked@test.local", "X", "01098765432"), "en");

        await using (var db = await _core.CreateDbContextAsync())
        {
            var row = await db.Notifications.SingleAsync(n => n.RelatedEntityId == result.Value.UserId);
            Assert.Equal("ar", row.Language);
        }
    }

    [Fact]
    public async Task Failed_registration_queues_no_email()
    {
        var dto = Dto("no.mail@test.local", "No Mail", "01011111111");
        dto.Password = dto.ConfirmPassword = "password";

        await RegisterAsync(dto, "ar");

        await using var db = await _core.CreateDbContextAsync();
        Assert.False(await db.Notifications.AnyAsync(n => n.Recipient == "no.mail@test.local"));
    }

    [Fact]
    public async Task Customers_without_email_do_not_collide_on_the_unique_index()
    {
        await using var db = await _core.CreateDbContextAsync();
        db.Customers.Add(new Customer { FullName = "No Email 1", Phone = "0100" });
        db.Customers.Add(new Customer { FullName = "No Email 2", Phone = "0101" });

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Unknown_language_falls_back_to_arabic()
    {
        var result = await RegisterAsync(Dto("lang@test.local", "Lang", "01012345678"), "fr");

        await using var db = await _core.CreateDbContextAsync();
        Assert.Equal("ar", (await db.Customers.SingleAsync(c => c.Id == result.Value.CustomerId)).PreferredLanguage);
    }

    private async Task<CarRental.Core.Common.Result<RegistrationResultDto>> RegisterAsync(RegisterCustomerDto dto, string language)
    {
        await using var scope = _core.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CustomerRegistrationService>().RegisterAsync(dto, language);
    }

    private static RegisterCustomerDto Dto(string email, string name, string phone) => new()
    {
        Email = email,
        FullName = name,
        Phone = phone,
        Password = "Passw0rdX",
        ConfirmPassword = "Passw0rdX",
    };
}
