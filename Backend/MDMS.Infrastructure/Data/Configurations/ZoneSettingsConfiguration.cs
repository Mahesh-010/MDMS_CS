
using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MDMS.Infrastructure.Data.Configurations;

public class ZoneSettingsConfiguration
    : IEntityTypeConfiguration<ZoneSettings>
{
    public void Configure(EntityTypeBuilder<ZoneSettings> builder)
    {
        builder.HasKey(s => s.Id);

        builder.HasOne<Zone>()
            .WithMany()
            .HasForeignKey(s => s.ZoneId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => s.ZoneId)
            .IsUnique();

        builder.Property(s => s.HighConsumptionThreshold)
            .HasPrecision(12, 3);

        builder.Property(s => s.LowConsumptionThreshold)
            .HasPrecision(12, 3);
    }
}
