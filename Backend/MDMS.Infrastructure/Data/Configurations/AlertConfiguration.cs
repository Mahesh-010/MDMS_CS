
using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MDMS.Infrastructure.Data.Configurations;

public class AlertConfiguration : IEntityTypeConfiguration<Alert>
{
    public void Configure(EntityTypeBuilder<Alert> builder)
    {
        builder.HasKey(a => a.Id);

        builder.Property(a => a.Title)
            .IsRequired()
            .HasMaxLength(150);

        builder.Property(a => a.Description)
            .HasMaxLength(500);

        builder.Property(a => a.Type)
            .HasMaxLength(50);

        builder.Property(a => a.Severity)
            .HasMaxLength(30);

        builder.Property(a => a.Status)
            .HasMaxLength(30);

        builder.HasOne<Zone>()
            .WithMany()
            .HasForeignKey(a => a.ZoneId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<Meter>()
            .WithMany()
            .HasForeignKey(a => a.MeterId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
