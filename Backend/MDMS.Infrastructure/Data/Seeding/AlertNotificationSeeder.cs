
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Infrastructure.Data.Seeding;

public static class AlertNotificationSeeder
{
    public static async Task SeedAsync(MDMSDbContext context)
    {
        if (!await context.Alerts.AnyAsync())
        {
            var alerts = new List<Alert>();

            for (int i = 1; i <= 20; i++)
            {
                alerts.Add(new Alert
                {
                    ZoneId = ((i - 1) % 4) + 1,
                    MeterId = null,
                    Title = $"Meter Alert {i}",
                    Description = $"Sample meter alert description {i}.",
                    Type = i % 2 == 0 ? "Consumption" : "MeterStatus",
                    Severity = i % 3 == 0 ? "Critical" : "Warning",
                    Status = i % 4 == 0 ? "Resolved" : "Open",
                    CreatedAt = DateTime.UtcNow.AddDays(-i)
                });
            }

            context.Alerts.AddRange(alerts);
            await context.SaveChangesAsync();
        }

        if (!await context.Notifications.AnyAsync())
        {
            var notifications = new List<Notification>();
            var customers = await context.Users
                .Where(u => u.Role == "Customer")
                .OrderBy(u => u.Id)
                .Take(15)
                .ToListAsync();

            int i = 1;

            foreach (var customer in customers)
            {
                notifications.Add(new Notification
                {
                    UserId = customer.Id,
                    Title = $"MDMS Notification {i}",
                    Message = $"This is a sample notification for {customer.FullName}.",
                    Type = i % 2 == 0 ? "Bill" : "System",
                    IsRead = i % 3 == 0,
                    CreatedAt = DateTime.UtcNow.AddDays(-i)
                });

                i++;
            }

            context.Notifications.AddRange(notifications);
            await context.SaveChangesAsync();
        }
    }
}
