using CarRental.Core.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CarRental.Core.Data.Configurations;

public class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        builder.Property(x => x.Number).HasMaxLength(30).IsUnicode(false).IsRequired();
        builder.Property(x => x.Type).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.VoidCause).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.VoidReason).HasMaxLength(500);
        builder.Property(x => x.CustomerName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.SearchCustomerName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.CustomerPhone).HasMaxLength(30);
        builder.Property(x => x.CustomerNationalId).HasMaxLength(50);
        builder.Property(x => x.CompanyNameAr).HasMaxLength(200);
        builder.Property(x => x.CompanyNameEn).HasMaxLength(200);
        builder.Property(x => x.CompanyPhone).HasMaxLength(30);
        builder.Property(x => x.CompanyEmail).HasMaxLength(256);
        builder.Property(x => x.CompanyAddress).HasMaxLength(500);
        builder.Property(x => x.TaxRegistrationNumber).HasMaxLength(50);
        builder.Property(x => x.CompanyLogoPath).HasMaxLength(500);

        // Filter syntax is SQL Server specific (D7).
        builder.HasIndex(x => x.Number).IsUnique().HasFilter("[IsDeleted] = 0");
        // D39: at most one non-void Rental invoice per booking.
        builder.HasIndex(x => x.BookingId).IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [Type] = 'Rental' AND [Status] <> 'Void'")
            .HasDatabaseName("IX_Invoices_BookingId_CurrentRental");
        builder.HasIndex(x => new { x.BookingId, x.Status }).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => new { x.IssueDate, x.Status }).HasFilter("[IsDeleted] = 0");

        builder.HasOne(x => x.Booking).WithMany().HasForeignKey(x => x.BookingId);
        builder.HasOne<Customers.Customer>().WithMany().HasForeignKey(x => x.CustomerId);
        builder.HasMany(x => x.Lines).WithOne(x => x.Invoice).HasForeignKey(x => x.InvoiceId);
    }
}

public class InvoiceLineConfiguration : IEntityTypeConfiguration<InvoiceLine>
{
    public void Configure(EntityTypeBuilder<InvoiceLine> builder)
    {
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Description).HasMaxLength(200);
    }
}

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.Property(x => x.Method).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(20).IsUnicode(false);
        builder.Property(x => x.GatewayTransactionId).HasMaxLength(100).IsUnicode(false);
        builder.Property(x => x.Notes).HasMaxLength(500);
        builder.Ignore(x => x.IsInvoiceMoney);
        builder.Ignore(x => x.PaidEffect);

        builder.HasIndex(x => x.BookingId).HasFilter("[IsDeleted] = 0");
        builder.HasIndex(x => x.InvoiceId).HasFilter("[IsDeleted] = 0 AND [InvoiceId] IS NOT NULL");
        builder.HasIndex(x => x.PaidAt).HasFilter("[IsDeleted] = 0");

        // D34: one row per gateway session and per gateway transaction, so a repeated webhook finds the row it already processed.
        builder.HasIndex(x => x.GatewayReference).IsUnique().HasFilter("[IsDeleted] = 0 AND [GatewayReference] IS NOT NULL");
        builder.HasIndex(x => x.GatewayTransactionId).IsUnique().HasFilter("[IsDeleted] = 0 AND [GatewayTransactionId] IS NOT NULL");

        builder.HasOne(x => x.Booking).WithMany().HasForeignKey(x => x.BookingId);
        builder.HasOne(x => x.Invoice).WithMany().HasForeignKey(x => x.InvoiceId);
    }
}
