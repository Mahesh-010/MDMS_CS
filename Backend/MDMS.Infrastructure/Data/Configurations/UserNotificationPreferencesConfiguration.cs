
using MDMS.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MDMS.Infrastructure.Data.Configurations;

public class UserNotificationPreferencesConfiguration
    : IEntityTypeConfiguration<UserNotificationPreferences>
{
    public void Configure(
        EntityTypeBuilder<UserNotificationPreferences> builder)
    {
        builder.HasKey(p => p.Id);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(p => p.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(p => p.UserId)
            .IsUnique();
    }
}
