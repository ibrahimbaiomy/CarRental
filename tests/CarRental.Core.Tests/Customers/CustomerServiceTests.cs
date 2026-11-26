using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Tests.Attachments;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Customers;

public sealed class CustomerFixture : IAsyncLifetime
{
    public CoreServicesFixture Core { get; } = new();

    public async Task InitializeAsync()
    {
        await Core.InitializeAsync();
        await using var scope = Core.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CarRental.Core.Data.Seed.IdentitySeeder>().SeedAsync(isDevelopment: false);
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

public class CustomerServiceTests : IClassFixture<CustomerFixture>
{
    private readonly CoreServicesFixture _core;

    public CustomerServiceTests(CustomerFixture fixture)
    {
        _core = fixture.Core;
        _core.CurrentUser.UserId = 3;
        _core.CurrentUser.SetRoles(AppRoles.Reception);
    }

    [Fact]
    public async Task Staff_creates_a_customer_without_account_with_normalized_numbers()
    {
        var id = await SaveAsync(Form("Walk In", "01011110000", email: "Walk.In@Test.Local", nationalId: " 290-0101 123 ", license: "lic 777"));

        var details = (await Service().GetAsync(id)).Value;
        Assert.False(details.HasAccount);
        Assert.Equal("2900101123", details.Form.NationalId);
        Assert.Equal("LIC777", details.Form.LicenseNumber);
        Assert.Equal("Walk.In@Test.Local", details.Form.Email);
        Assert.False(details.License.IsComplete);
        Assert.Contains(LicenseField.LicenseExpiry, details.License.Missing);
    }

    [Fact]
    public async Task Duplicate_email_national_id_and_license_block_and_show_the_existing_customer()
    {
        var existing = await SaveAsync(Form("Original", "01022220000", email: "dup.cust@test.local", nationalId: "DUP12345", license: "DUPLIC1"));

        var copy = Form("Copy", "01033330000", email: " DUP.cust@test.local ", nationalId: "dup-12345", license: "dup lic1");
        var result = await Service().SaveAsync(copy);

        Assert.Equal(
            [CustomerErrors.EmailUsedByCustomer, CustomerErrors.LicenseNumberInUse, CustomerErrors.NationalIdInUse],
            result.Errors.Select(e => e.Code).Order());
        var matches = (await Service().FindMatchesAsync(copy)).Value;
        Assert.All(matches, m => Assert.Equal(existing, m.Id));
        Assert.Equal(3, matches.Count);
    }

    [Fact]
    public async Task Empty_date_of_birth_is_filled_from_an_egyptian_id_and_a_typed_date_is_kept()
    {
        var filled = await SaveAsync(Form("From ID", "01044440001", nationalId: "29506151234567"));
        Assert.Equal(new DateOnly(1995, 6, 15), (await Service().GetAsync(filled)).Value.Form.DateOfBirth);

        var typed = Form("Typed DOB", "01044440002", nationalId: "29506151234568");
        typed.DateOfBirth = new DateOnly(1995, 6, 16);
        var keptId = await SaveAsync(typed);
        Assert.Equal(new DateOnly(1995, 6, 16), (await Service().GetAsync(keptId)).Value.Form.DateOfBirth);

        var passport = await SaveAsync(Form("Passport", "01044440003", nationalId: "A1234567"));
        Assert.Null((await Service().GetAsync(passport)).Value.Form.DateOfBirth);
    }

    [Fact]
    public async Task Duplicate_phone_warns_until_confirmed()
    {
        await SaveAsync(Form("Phone One", "+20 100 444 5555"));

        var second = Form("Phone Two", "+201004445555");
        Assert.Equal(CustomerErrors.PhoneInUse, (await Service().SaveAsync(second)).Errors.Single().Code);

        var saved = await Service().SaveAsync(second, confirmDuplicatePhone: true);
        Assert.True(saved.IsSuccess);
    }

    [Fact]
    public async Task Invalid_numbers_and_future_birth_date_are_rejected()
    {
        var form = Form("Bad", "01055550000", nationalId: "12*4", license: "ABC");
        form.DateOfBirth = _core.Services.GetRequiredService<IClock>().Today.AddDays(1);

        var result = await Service().SaveAsync(form);

        Assert.Equal(
            [CustomerErrors.InvalidDateOfBirth, CustomerErrors.InvalidLicenseNumber, CustomerErrors.InvalidNationalId],
            result.Errors.Select(e => e.Code).Order());
    }

    [Fact]
    public async Task Email_of_a_customer_with_an_account_is_not_changed_by_staff()
    {
        var customerId = await CreateRenterAsync("linked.email@test.local");

        var form = (await Service().GetAsync(customerId)).Value.Form;
        form.Email = "changed@test.local";
        form.FullName = "Renamed By Staff";
        Assert.True((await Service().SaveAsync(form)).IsSuccess);

        var after = (await Service().GetAsync(customerId)).Value.Form;
        Assert.Equal("linked.email@test.local", after.Email);
        Assert.Equal("Renamed By Staff", after.FullName);
    }

    [Fact]
    public async Task Stale_edit_is_a_concurrency_conflict()
    {
        var id = await SaveAsync(Form("Conc", "01066660000"));
        var a = (await Service().GetAsync(id)).Value.Form;
        var b = (await Service().GetAsync(id)).Value.Form;

        a.Notes = "first";
        Assert.True((await Service().SaveAsync(a)).IsSuccess);
        b.Notes = "second";

        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Service().SaveAsync(b)).Errors.Single().Code);
    }

    [Fact]
    public async Task Delete_is_blocked_for_customers_with_an_account_and_soft_deletes_documents_otherwise()
    {
        var linked = await CreateRenterAsync("linked.delete@test.local");
        Assert.Equal(CustomerErrors.HasAccount, (await Service().DeleteAsync(linked)).Errors.Single().Code);

        var id = await SaveAsync(Form("To Delete", "01077770000", nationalId: "DEL12345"));
        var doc = (await Service().UploadDocumentAsync(id, AttachmentKind.NationalId, "id.png", new MemoryStream(UploadRulesTests.Png))).Value;

        Assert.True((await Service().DeleteAsync(id)).IsSuccess);

        await using var db = await _core.CreateDbContextAsync();
        Assert.True((await db.Attachments.IgnoreQueryFilters().SingleAsync(a => a.Id == doc.Id)).IsDeleted);
        // The national ID is free again for a new customer.
        Assert.True((await Service().SaveAsync(Form("Reuse", "01077770001", nationalId: "DEL12345"))).IsSuccess);
    }

    [Fact]
    public async Task Blacklist_needs_admin_or_operations_and_a_reason()
    {
        var id = await SaveAsync(Form("Black", "01088880000"));

        Assert.Equal(CommonErrors.Forbidden, (await Service().SetBlacklistAsync(id, true, "x")).Errors.Single().Code);

        _core.CurrentUser.SetRoles(AppRoles.Operations);
        Assert.Equal(CustomerErrors.BlacklistReasonRequired, (await Service().SetBlacklistAsync(id, true, " ")).Errors.Single().Code);
        Assert.True((await Service().SetBlacklistAsync(id, true, "Damaged two cars")).IsSuccess);

        var details = (await Service().GetAsync(id)).Value;
        Assert.True(details.IsBlacklisted);
        Assert.Equal("Damaged two cars", details.BlacklistReason);
        Assert.NotNull(details.BlacklistedAt);
        Assert.Contains((await Service().ListAsync(new CustomerFilterDto { BlacklistedOnly = true })).Value.Items, c => c.Id == id);

        Assert.True((await Service().SetBlacklistAsync(id, false, null)).IsSuccess);
        details = (await Service().GetAsync(id)).Value;
        Assert.False(details.IsBlacklisted);
        Assert.Null(details.BlacklistReason);
    }

    [Fact]
    public async Task Accountant_views_but_cannot_edit_and_only_admin_manages_the_login()
    {
        var id = await SaveAsync(Form("Perm", "01099990000"));
        var linked = await CreateRenterAsync("linked.account@test.local");

        _core.CurrentUser.SetRoles(AppRoles.Accountant);
        Assert.True((await Service().GetAsync(id)).IsSuccess);
        Assert.Equal(CommonErrors.Forbidden, (await Service().SaveAsync(Form("X", "0100"))).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await Service().UploadDocumentAsync(id, AttachmentKind.Other, "a.png", new MemoryStream(UploadRulesTests.Png))).Errors.Single().Code);

        _core.CurrentUser.SetRoles(AppRoles.Operations);
        Assert.Equal(CommonErrors.Forbidden, (await Service().SetAccountActiveAsync(linked, false)).Errors.Single().Code);

        _core.CurrentUser.SetRoles(AppRoles.Admin);
        Assert.Equal(CustomerErrors.NoAccount, (await Service().SetAccountActiveAsync(id, false)).Errors.Single().Code);
        Assert.True((await Service().SetAccountActiveAsync(linked, false)).IsSuccess);
        Assert.False((await Service().GetAsync(linked)).Value.AccountActive);
    }

    [Fact]
    public async Task Search_matches_name_phone_and_normalized_numbers()
    {
        var id = await SaveAsync(Form("Searchable Person", "0111 222 3344", nationalId: "SRCH98765"));

        foreach (var term in new[] { "Searchable", "01112223344", "srch-98765" })
        {
            var page = (await Service().ListAsync(new CustomerFilterDto { Search = term })).Value;
            Assert.Contains(page.Items, c => c.Id == id);
        }
    }

    private CustomerService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<CustomerService>();

    private async Task<int> SaveAsync(CustomerEditDto form)
    {
        var result = await Service().SaveAsync(form);
        Assert.True(result.IsSuccess, string.Join(",", result.Errors.Select(e => e.Code)));
        return result.Value;
    }

    private static CustomerEditDto Form(string name, string phone, string? email = null, string? nationalId = null, string? license = null) => new()
    {
        FullName = name,
        Phone = phone,
        Email = email,
        NationalId = nationalId,
        LicenseNumber = license,
        PreferredLanguage = "ar",
    };

    private async Task<int> CreateRenterAsync(string email)
    {
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Renter" };
        Assert.True((await users.CreateAsync(user, "Passw0rdX")).Succeeded);
        await users.AddToRoleAsync(user, AppRoles.Customer);

        await using var db = await _core.CreateDbContextAsync();
        var customer = new Customer { FullName = "Renter", Phone = "0100" + user.Id, ApplicationUserId = user.Id };
        customer.SetEmail(email);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }
}
