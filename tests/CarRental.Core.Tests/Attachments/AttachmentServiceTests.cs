using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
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
    public async Task Staff_upload_is_stored_privately_and_can_be_opened()
    {
        var bytes = UploadRulesTests.Pdf.Concat(new byte[500]).ToArray();

        var upload = await Service().UploadPrivateAsync(AttachmentEntityTypes.Customer, 42, "C:\\scans\\License.PDF", new MemoryStream(bytes));

        Assert.True(upload.IsSuccess);
        await using (var db = await _core.CreateDbContextAsync())
        {
            var row = await db.Attachments.SingleAsync(a => a.Id == upload.Value);
            Assert.True(row.IsPrivate);
            Assert.Equal("application/pdf", row.ContentType);
            Assert.Equal("License.pdf", row.OriginalFileName);
            Assert.Equal(bytes.Length, row.Size);
            Assert.Equal(10, row.CreatedBy);
            Assert.True(_core.Storage.Files.ContainsKey((StorageArea.Private, row.Path)));
        }

        var opened = await Service().OpenPrivateAsync(upload.Value);
        Assert.True(opened.IsSuccess);
        using var copy = new MemoryStream();
        await opened.Value.Content.CopyToAsync(copy);
        Assert.Equal(bytes, copy.ToArray());
    }

    [Fact]
    public async Task Disguised_file_is_rejected_whatever_its_name()
    {
        var result = await Service().UploadPrivateAsync(AttachmentEntityTypes.Customer, 1, "photo.jpg", new MemoryStream(UploadRulesTests.Exe));

        Assert.Equal(UploadErrors.TypeNotAllowed, result.Errors.Single().Code);
    }

    [Fact]
    public async Task Customers_and_anonymous_users_cannot_upload_or_open_private_files()
    {
        var upload = await Service().UploadPrivateAsync(AttachmentEntityTypes.Customer, 7, "id.png", new MemoryStream(UploadRulesTests.Png));

        _core.CurrentUser.SetRoles(AppRoles.Customer);
        Assert.Equal(CommonErrors.Forbidden, (await Service().OpenPrivateAsync(upload.Value)).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden,
            (await Service().UploadPrivateAsync(AttachmentEntityTypes.Customer, 7, "id.png", new MemoryStream(UploadRulesTests.Png))).Errors.Single().Code);

        _core.CurrentUser.SetRoles();
        Assert.Equal(CommonErrors.Forbidden, (await Service().OpenPrivateAsync(upload.Value)).Errors.Single().Code);
    }

    [Fact]
    public async Task Soft_deleted_attachment_is_not_found_but_the_file_stays()
    {
        var upload = await Service().UploadPrivateAsync(AttachmentEntityTypes.Customer, 9, "x.png", new MemoryStream(UploadRulesTests.Png));
        string path;
        await using (var db = await _core.CreateDbContextAsync())
        {
            var row = await db.Attachments.SingleAsync(a => a.Id == upload.Value);
            path = row.Path;
            db.Attachments.Remove(row);
            await db.SaveChangesAsync();
        }

        Assert.Equal(CommonErrors.NotFound, (await Service().OpenPrivateAsync(upload.Value)).Errors.Single().Code);
        Assert.True(_core.Storage.Files.ContainsKey((StorageArea.Private, path))); // D8: never removed from disk
    }

    private AttachmentService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<AttachmentService>();
}
