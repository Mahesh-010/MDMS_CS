
using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MDMS.Infrastructure.Data.Configurations;

public class MeterConfiguration : IEntityTypeConfiguration<Meter>
{
    public void Configure(EntityTypeBuilder<Meter> builder)
    {
        builder.HasKey(m => m.Id);

        builder.Property(m => m.MeterNumber)
            .IsRequired()
            .HasMaxLength(50);

        builder.HasIndex(m => m.MeterNumber)
            .IsUnique();

        builder.Property(m => m.Status)
            .HasMaxLength(30);

        builder.Property(m => m.TariffCategory)
            .HasMaxLength(50);

        builder.Property(m => m.LastReading)
            .HasPrecision(12, 3);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(m => m.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Zone>()
            .WithMany()
            .HasForeignKey(m => m.ZoneId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
