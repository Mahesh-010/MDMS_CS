
using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MDMS.Infrastructure.Data.Configurations;

public class MeterReadingConfiguration
    : IEntityTypeConfiguration<MeterReading>
{
    public void Configure(EntityTypeBuilder<MeterReading> builder)
    {
        builder.HasKey(r => r.Id);

        builder.Property(r => r.ReadingValue)
            .HasPrecision(12, 3);

        builder.Property(r => r.Source)
            .HasMaxLength(50);

        builder.Property(r => r.Notes)
            .HasMaxLength(500);

        builder.HasOne<Meter>()
            .WithMany()
            .HasForeignKey(r => r.MeterId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(r => new { r.MeterId, r.ReadingTimestamp });
    }
}
