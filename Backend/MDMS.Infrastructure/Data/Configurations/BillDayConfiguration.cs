
using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MDMS.Infrastructure.Data.Configurations;

public class BillDayConfiguration : IEntityTypeConfiguration<BillDay>
{
    public void Configure(EntityTypeBuilder<BillDay> builder)
    {
        builder.HasKey(b => b.Id);

        builder.Property(b => b.ReadingValue)
            .HasPrecision(12, 3);

        builder.Property(b => b.Consumption)
            .HasPrecision(12, 3);

        builder.Property(b => b.Cost)
            .HasPrecision(12, 2);

        builder.HasOne<Bill>()
            .WithMany()
            .HasForeignKey(b => b.BillId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
