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

public class CustomerSelfServiceTests : IClassFixture<CustomerFixture>
{
    private readonly CoreServicesFixture _core;

    public CustomerSelfServiceTests(CustomerFixture fixture)
    {
        _core = fixture.Core;
    }

    [Fact]
    public async Task Renter_completes_license_data_on_their_own_record()
    {
        var (customerId, userId) = await CreateRenterAsync("complete.me@test.local");
        ActAs(userId);

        var view = (await Service().GetAsync()).Value;
        Assert.False(view.License.IsComplete);
        Assert.Equal("complete.me@test.local", view.Email);

        view.Form.NationalId = " 2950101-123 ";
        view.Form.LicenseNumber = "lic 5555";
        view.Form.LicenseExpiry = Today().AddYears(2);
        view.Form.DateOfBirth = Today().AddYears(-30);
        view.Form.FullName = "Completed Renter";
        Assert.True((await Service().UpdateAsync(view.Form)).IsSuccess);

        var after = (await Service().GetAsync()).Value;
        Assert.True(after.License.IsComplete);
        Assert.Equal("2950101123", after.Form.NationalId);
        Assert.Equal("Completed Renter", after.Form.FullName);

        await using var db = await _core.CreateDbContextAsync();
        var stored = await db.Customers.SingleAsync(c => c.Id == customerId);
        Assert.Equal("complete.me@test.local", stored.Email); // the login email never changes here
        Assert.Equal(userId, stored.UpdatedBy);
    }

    [Fact]
    public async Task Renter_date_of_birth_is_filled_from_an_egyptian_id_when_empty()
    {
        var (_, userId) = await CreateRenterAsync("dob.from.id@test.local");
        ActAs(userId);
        var form = (await Service().GetAsync()).Value.Form;
        form.NationalId = "30101021234567";
        form.DateOfBirth = null;

        Assert.True((await Service().UpdateAsync(form)).IsSuccess);

        Assert.Equal(new DateOnly(2001, 1, 2), (await Service().GetAsync()).Value.Form.DateOfBirth);
    }

    [Fact]
    public async Task Number_of_another_customer_gets_the_generic_contact_us_error()
    {
        await using (var db = await _core.CreateDbContextAsync())
        {
            db.Customers.Add(new Customer { FullName = "Someone Else", Phone = "0123", NationalId = "TAKEN98765" });
            await db.SaveChangesAsync();
        }

        var (_, userId) = await CreateRenterAsync("dup.self@test.local");
        ActAs(userId);
        var form = (await Service().GetAsync()).Value.Form;
        form.NationalId = "taken-98765";

        var result = await Service().UpdateAsync(form);

        Assert.Equal(CustomerErrors.DuplicateDocumentContactUs, result.Errors.Single().Code);
    }

    [Fact]
    public async Task Invalid_values_are_rejected()
    {
        var (_, userId) = await CreateRenterAsync("invalid.self@test.local");
        ActAs(userId);
        var form = (await Service().GetAsync()).Value.Form;
        form.LicenseNumber = "ab";
        form.DateOfBirth = Today().AddDays(1);

        var result = await Service().UpdateAsync(form);

        Assert.Equal([CustomerErrors.InvalidDateOfBirth, CustomerErrors.InvalidLicenseNumber], result.Errors.Select(e => e.Code).Order());
    }

    [Fact]
    public async Task Renter_manages_own_documents_only()
    {
        var (otherCustomerId, _) = await CreateRenterAsync("other.docs@test.local");
        var staffUpload = await StaffDocumentAsync(otherCustomerId);

        var (_, userId) = await CreateRenterAsync("mine.docs@test.local");
        ActAs(userId);
        var mine = (await Service().UploadDocumentAsync(AttachmentKind.License, "front.jpg", new MemoryStream(UploadRulesTests.Jpeg))).Value;

        var view = (await Service().GetAsync()).Value;
        Assert.Equal([mine.Id], view.Documents.Select(d => d.Id));
        Assert.Equal(CommonErrors.NotFound, (await Service().DeleteDocumentAsync(staffUpload)).Errors.Single().Code);
        Assert.True((await Service().DeleteDocumentAsync(mine.Id)).IsSuccess);
        Assert.Empty((await Service().GetAsync()).Value.Documents);
    }

    [Fact]
    public async Task Staff_and_anonymous_users_cannot_use_the_renter_service_and_staff_fields_stay_hidden()
    {
        var (customerId, userId) = await CreateRenterAsync("hidden.fields@test.local");
        await using (var db = await _core.CreateDbContextAsync())
        {
            var c = await db.Customers.SingleAsync(x => x.Id == customerId);
            c.IsBlacklisted = true;
            c.BlacklistReason = "internal";
            c.Notes = "internal note";
            await db.SaveChangesAsync();
        }

        ActAs(userId);
        var view = (await Service().GetAsync()).Value;
        Assert.DoesNotContain(typeof(MyProfileViewDto).GetProperties(), p => p.Name.Contains("Blacklist") || p.Name == "Notes");
        Assert.True((await Service().UpdateAsync(view.Form)).IsSuccess);
        await using (var db = await _core.CreateDbContextAsync())
        {
            var c = await db.Customers.SingleAsync(x => x.Id == customerId);
            Assert.True(c.IsBlacklisted); // unchanged by the renter's save
            Assert.Equal("internal note", c.Notes);
        }

        _core.CurrentUser.SetRoles(AppRoles.Admin);
        Assert.Equal(CommonErrors.Forbidden, (await Service().GetAsync()).Errors.Single().Code);

        _core.CurrentUser.UserId = null;
        _core.CurrentUser.SetRoles();
        Assert.Equal(CommonErrors.Forbidden, (await Service().GetAsync()).Errors.Single().Code);
    }

    private CustomerSelfService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<CustomerSelfService>();

    private DateOnly Today() => _core.Services.GetRequiredService<IClock>().Today;

    private void ActAs(int userId)
    {
        _core.CurrentUser.UserId = userId;
        _core.CurrentUser.SetRoles(AppRoles.Customer);
    }

    private async Task<long> StaffDocumentAsync(int customerId)
    {
        _core.CurrentUser.UserId = 3;
        _core.CurrentUser.SetRoles(AppRoles.Reception);
        var service = _core.CreateScope().ServiceProvider.GetRequiredService<CustomerService>();
        return (await service.UploadDocumentAsync(customerId, AttachmentKind.NationalId, "id.png", new MemoryStream(UploadRulesTests.Png))).Value.Id;
    }

    private async Task<(int CustomerId, int UserId)> CreateRenterAsync(string email)
    {
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Renter" };
        Assert.True((await users.CreateAsync(user, "Passw0rdX")).Succeeded);
        await users.AddToRoleAsync(user, AppRoles.Customer);

        await using var db = await _core.CreateDbContextAsync();
        var customer = new Customer { FullName = "Renter", Phone = "0122" + user.Id, ApplicationUserId = user.Id };
        customer.SetEmail(email);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return (customer.Id, user.Id);
    }
}
