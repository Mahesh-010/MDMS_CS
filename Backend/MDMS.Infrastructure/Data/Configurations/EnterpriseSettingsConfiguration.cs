
using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MDMS.Infrastructure.Data.Configurations;

public class EnterpriseSettingsConfiguration
    : IEntityTypeConfiguration<EnterpriseSettings>
{
    public void Configure(EntityTypeBuilder<EnterpriseSettings> builder)
    {
        builder.HasKey(s => s.Id);

        builder.Property(s => s.TimeZone)
            .HasMaxLength(100);

        builder.Property(s => s.DefaultLanguage)
            .HasMaxLength(50);

        builder.Property(s => s.Currency)
            .HasMaxLength(10);
    }
}
