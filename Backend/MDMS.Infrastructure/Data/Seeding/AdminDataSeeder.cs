
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Infrastructure.Data.Seeding;

public static class AdminDataSeeder
{
    public static async Task SeedAsync(MDMSDbContext context)
    {
        if (!await context.ZoneSettings.AnyAsync())
        {
            var settings = new List<ZoneSettings>();

            for (int zoneId = 1; zoneId <= 4; zoneId++)
            {
                settings.Add(new ZoneSettings
                {
                    ZoneId = zoneId,
                    HighConsumptionThreshold = 500,
                    LowConsumptionThreshold = 10,
                    AbnormalReadingFrequency = 5,
                    InactiveMeterDuration = 30,
                    EmailNotificationsEnabled = true,
                    SmsNotificationsEnabled = true
                });
            }

            context.ZoneSettings.AddRange(settings);
            await context.SaveChangesAsync();
        }

        if (!await context.EnterpriseSettings.AnyAsync())
        {
            context.EnterpriseSettings.Add(new EnterpriseSettings
            {
                DataRetentionPeriod = 365,
                AutoLogoutDuration = 30,
                AuditLogRetentionPeriod = 730,
                TimeZone = "Asia/Kolkata",
                DefaultLanguage = "English",
                Currency = "INR",
                EmailNotificationsEnabled = true,
                SmsNotificationsEnabled = true
            });

            await context.SaveChangesAsync();
        }

        if (!await context.UserNotificationPreferences.AnyAsync())
        {
            var users = await context.Users.ToListAsync();

            var preferences = users.Select(user =>
                new UserNotificationPreferences
                {
                    UserId = user.Id,
                    EmailEnabled = true,
                    SmsEnabled = true
                }).ToList();

            context.UserNotificationPreferences.AddRange(preferences);
            await context.SaveChangesAsync();
        }

        if (!await context.AuditLogs.AnyAsync())
        {
            var logs = new List<AuditLog>();

            for (int i = 1; i <= 30; i++)
            {
                logs.Add(new AuditLog
                {
                    UserId = ((i - 1) % 4) + 1,
                    Action = i % 2 == 0 ? "View" : "Login",
                    Resource = i % 2 == 0 ? "Meter Management" : "Dashboard",
                    Status = "Success",
                    Timestamp = DateTime.UtcNow.AddDays(-i),
                    Details = $"Sample audit log entry {i}."
                });
            }

            context.AuditLogs.AddRange(logs);
            await context.SaveChangesAsync();
        }
    }
}
