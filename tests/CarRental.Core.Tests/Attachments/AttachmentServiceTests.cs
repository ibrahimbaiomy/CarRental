using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Customers;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Attachments;

public class AttachmentServiceTests : IClassFixture<CoreServicesFixture>
{
    private readonly CoreServicesFixture _core;

    public AttachmentServiceTests(CoreServicesFixture core)
    {
        _core = core;
        _core.CurrentUser.UserId = 10;
        _core.CurrentUser.SetRoles(AppRoles.Reception);
    }

    [Fact]
    public async Task Stored_document_is_private_with_its_kind_and_staff_can_open_it()
    {
        var bytes = UploadRulesTests.Pdf.Concat(new byte[500]).ToArray();

        var stored = await Service().StorePrivateAsync(AttachmentEntityTypes.Customer, 42, AttachmentKind.License, "C:\\scans\\License.PDF", new MemoryStream(bytes));

        Assert.True(stored.IsSuccess);
        Assert.Equal(AttachmentKind.License, stored.Value.Kind);
        Assert.Equal("License.pdf", stored.Value.FileName);
        await using (var db = await _core.CreateDbContextAsync())
        {
            var row = await db.Attachments.SingleAsync(a => a.Id == stored.Value.Id);
            Assert.True(row.IsPrivate);
            Assert.Equal("application/pdf", row.ContentType);
            Assert.Equal(10, row.CreatedBy);
            Assert.True(_core.Storage.Files.ContainsKey((StorageArea.Private, row.Path)));
        }

        _core.CurrentUser.SetRoles(AppRoles.Accountant); // view-only staff may open documents
        var opened = await Service().OpenPrivateAsync(stored.Value.Id);
        Assert.True(opened.IsSuccess);
        using var copy = new MemoryStream();
        await opened.Value.Content.CopyToAsync(copy);
        Assert.Equal(bytes, copy.ToArray());
    }

    [Fact]
    public async Task Disguised_file_is_rejected_whatever_its_name()
    {
        var result = await Service().StorePrivateAsync(AttachmentEntityTypes.Customer, 1, AttachmentKind.Other, "photo.jpg", new MemoryStream(UploadRulesTests.Exe));

        Assert.Equal(UploadErrors.TypeNotAllowed, result.Errors.Single().Code);
    }

    [Fact]
    public async Task Renter_opens_own_documents_but_not_another_customers_and_anonymous_opens_nothing()
    {
        var (ownCustomerId, userId) = await CreateRenterAsync("own.docs@test.local");
        var own = (await Service().StorePrivateAsync(AttachmentEntityTypes.Customer, ownCustomerId, AttachmentKind.NationalId, "id.png", new MemoryStream(UploadRulesTests.Png))).Value;
        var other = (await Service().StorePrivateAsync(AttachmentEntityTypes.Customer, ownCustomerId + 1000, AttachmentKind.License, "x.png", new MemoryStream(UploadRulesTests.Png))).Value;

        _core.CurrentUser.UserId = userId;
        _core.CurrentUser.SetRoles(AppRoles.Customer);
        Assert.True((await Service().OpenPrivateAsync(own.Id)).IsSuccess);
        Assert.Equal(CommonErrors.Forbidden, (await Service().OpenPrivateAsync(other.Id)).Errors.Single().Code);

        _core.CurrentUser.UserId = null;
        _core.CurrentUser.SetRoles();
        Assert.Equal(CommonErrors.Forbidden, (await Service().OpenPrivateAsync(own.Id)).Errors.Single().Code);
    }

    [Fact]
    public async Task Soft_deleted_attachment_is_not_found_but_the_file_stays()
    {
        var stored = (await Service().StorePrivateAsync(AttachmentEntityTypes.Customer, 9, AttachmentKind.Other, "x.png", new MemoryStream(UploadRulesTests.Png))).Value;
        string path;
        await using (var db = await _core.CreateDbContextAsync())
        {
            path = (await db.Attachments.SingleAsync(a => a.Id == stored.Id)).Path;
        }

        Assert.True((await Service().SoftDeleteAsync(AttachmentEntityTypes.Customer, 9, stored.Id)).IsSuccess);

        Assert.Equal(CommonErrors.NotFound, (await Service().OpenPrivateAsync(stored.Id)).Errors.Single().Code);
        Assert.True(_core.Storage.Files.ContainsKey((StorageArea.Private, path))); // D8: never removed from disk
        Assert.DoesNotContain(await Service().ListAsync(AttachmentEntityTypes.Customer, 9), a => a.Id == stored.Id);
    }

    [Fact]
    public async Task Delete_only_works_for_the_given_owner()
    {
        var stored = (await Service().StorePrivateAsync(AttachmentEntityTypes.Customer, 77, AttachmentKind.Other, "x.png", new MemoryStream(UploadRulesTests.Png))).Value;

        Assert.Equal(CommonErrors.NotFound, (await Service().SoftDeleteAsync(AttachmentEntityTypes.Customer, 78, stored.Id)).Errors.Single().Code);
    }

    private AttachmentService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<AttachmentService>();

    private async Task<(int CustomerId, int UserId)> CreateRenterAsync(string email)
    {
        await using var scope = _core.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FullName = "Renter" };
        Assert.True((await users.CreateAsync(user, "Passw0rdX")).Succeeded);

        await using var db = await _core.CreateDbContextAsync();
        var customer = new Customer { FullName = "Renter", Phone = "0100", ApplicationUserId = user.Id };
        customer.SetEmail(email);
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return (customer.Id, user.Id);
    }
}
