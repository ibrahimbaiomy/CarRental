using CarRental.Core.Common;
using CarRental.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace CarRental.Core.Tests.Data;

/// <summary>Test-only entity used to check the base entity conventions without depending on business entities.</summary>
public class SampleItem : BaseEntity<int>
{
    public string Name { get; set; } = string.Empty;

    public int? ParentId { get; set; }

    public SampleItem? Parent { get; set; }

    public DateTimeOffset? DueAt { get; set; }
}

public class TestAppDbContext : AppDbContext
{
    public TestAppDbContext(DbContextOptions<TestAppDbContext> options)
        : base(options)
    {
    }

    public DbSet<SampleItem> SampleItems => Set<SampleItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Register test entities first so the base conventions (filter, rowversion, restrict) apply to them.
        modelBuilder.Entity<SampleItem>(b =>
        {
            b.Property(x => x.Name).HasMaxLength(100);
            b.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId);
        });

        base.OnModelCreating(modelBuilder);
    }
}
