using CarRental.Core.Data.Interceptors;
using CarRental.Core.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Data;

public sealed class BaseEntityDatabaseFixture : IAsyncLifetime
{
    public string ConnectionString { get; } = TestDatabase.CreateConnectionString("BaseEntity");

    public TestCurrentUser CurrentUser { get; } = new();

    public TestAppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<TestAppDbContext>()
            .UseSqlServer(ConnectionString)
            .AddInterceptors(new AuditSoftDeleteInterceptor(CurrentUser, TimeProvider.System))
            .Options;
        return new TestAppDbContext(options);
    }

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
    }
}

public class BaseEntityConventionsTests : IClassFixture<BaseEntityDatabaseFixture>
{
    private readonly BaseEntityDatabaseFixture _fixture;

    public BaseEntityConventionsTests(BaseEntityDatabaseFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task Remove_soft_deletes_the_row_and_hides_it_from_queries()
    {
        _fixture.CurrentUser.UserId = 7;
        var id = await AddItemAsync("to delete");

        await using (var db = _fixture.CreateContext())
        {
            var item = await db.SampleItems.SingleAsync(x => x.Id == id);
            db.SampleItems.Remove(item);
            await db.SaveChangesAsync();
        }

        await using (var db = _fixture.CreateContext())
        {
            Assert.False(await db.SampleItems.AnyAsync(x => x.Id == id));

            var stored = await db.SampleItems.IgnoreQueryFilters().SingleAsync(x => x.Id == id);
            Assert.True(stored.IsDeleted);
            Assert.NotNull(stored.DeletedAt);
            Assert.Equal(TimeSpan.Zero, stored.DeletedAt!.Value.Offset);
            Assert.Equal(7, stored.DeletedBy);
        }
    }

    [Fact]
    public async Task Removing_a_parent_does_not_delete_its_children()
    {
        int parentId;
        int childId;
        await using (var db = _fixture.CreateContext())
        {
            var parent = new SampleItem { Name = "parent" };
            var child = new SampleItem { Name = "child", Parent = parent };
            db.SampleItems.AddRange(parent, child);
            await db.SaveChangesAsync();
            parentId = parent.Id;
            childId = child.Id;
        }

        await using (var db = _fixture.CreateContext())
        {
            db.SampleItems.Remove(await db.SampleItems.SingleAsync(x => x.Id == parentId));
            await db.SaveChangesAsync();
        }

        await using (var db = _fixture.CreateContext())
        {
            var child = await db.SampleItems.SingleAsync(x => x.Id == childId);
            Assert.False(child.IsDeleted);
            Assert.Equal(2, await db.SampleItems.IgnoreQueryFilters().CountAsync(x => x.Id == parentId || x.Id == childId));
        }
    }

    [Fact]
    public async Task Audit_columns_are_filled_on_insert_and_update()
    {
        _fixture.CurrentUser.UserId = 3;
        var id = await AddItemAsync("audited");

        _fixture.CurrentUser.UserId = 4;
        await using (var db = _fixture.CreateContext())
        {
            var item = await db.SampleItems.SingleAsync(x => x.Id == id);
            item.Name = "changed";
            await db.SaveChangesAsync();
        }

        await using (var db = _fixture.CreateContext())
        {
            var item = await db.SampleItems.SingleAsync(x => x.Id == id);
            Assert.Equal(3, item.CreatedBy);
            Assert.Equal(4, item.UpdatedBy);
            Assert.NotNull(item.UpdatedAt);
            Assert.True(item.UpdatedAt >= item.CreatedAt);
        }
    }

    [Fact]
    public async Task System_actions_have_null_audit_user()
    {
        _fixture.CurrentUser.UserId = null;
        var id = await AddItemAsync("system");

        await using var db = _fixture.CreateContext();
        var item = await db.SampleItems.SingleAsync(x => x.Id == id);
        Assert.Null(item.CreatedBy);
    }

    [Fact]
    public async Task Concurrent_update_with_stale_row_version_fails()
    {
        var id = await AddItemAsync("concurrency");

        await using var first = _fixture.CreateContext();
        await using var second = _fixture.CreateContext();
        var a = await first.SampleItems.SingleAsync(x => x.Id == id);
        var b = await second.SampleItems.SingleAsync(x => x.Id == id);

        a.Name = "first";
        await first.SaveChangesAsync();

        b.Name = "second";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
    }

    [Fact]
    public async Task DateTimeOffset_values_are_stored_as_utc_with_offset_zero()
    {
        var cairoTime = new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.FromHours(2));
        int id;
        await using (var db = _fixture.CreateContext())
        {
            var item = new SampleItem { Name = "utc", DueAt = cairoTime };
            db.SampleItems.Add(item);
            await db.SaveChangesAsync();
            id = item.Id;
        }

        await using (var db = _fixture.CreateContext())
        {
            var stored = await db.SampleItems.SingleAsync(x => x.Id == id);
            Assert.Equal(TimeSpan.Zero, stored.DueAt!.Value.Offset);
            Assert.Equal(cairoTime, stored.DueAt.Value); // same instant
            Assert.Equal(TimeSpan.Zero, stored.CreatedAt.Offset);

            // Query parameters are converted too.
            Assert.True(await db.SampleItems.AnyAsync(x => x.Id == id && x.DueAt == cairoTime));
        }
    }

    private async Task<int> AddItemAsync(string name)
    {
        await using var db = _fixture.CreateContext();
        var item = new SampleItem { Name = name };
        db.SampleItems.Add(item);
        await db.SaveChangesAsync();
        return item.Id;
    }
}
