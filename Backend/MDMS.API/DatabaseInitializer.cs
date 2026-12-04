using System.ComponentModel.DataAnnotations;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API;

public static class DatabaseInitializer
{
    public static async Task InitializeAsync(
        IServiceProvider services,
        IConfiguration configuration,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        var environment = services.GetRequiredService<IHostEnvironment>();
        if (!environment.IsEnvironment("Testing"))
        {
            var migrationConnectionString = configuration.GetConnectionString("MDMS_Migrations");
            if (migrationConnectionString is not null)
            {
                dbContext.Database.SetConnectionString(migrationConnectionString);
            }

            await dbContext.Database.MigrateAsync(cancellationToken);
        }
        else
        {
            return;
        }

        if (!await dbContext.Zones.AnyAsync(cancellationToken))
        {
            dbContext.Zones.Add(new Zone
            {
                Code = "MNG-CENTRAL",
                Name = "Mangaluru Central",
                City = "Mangaluru",
                State = "Karnataka"
            });
        }

        if (!await dbContext.EnterpriseSettings.AnyAsync(cancellationToken))
        {
            dbContext.EnterpriseSettings.Add(new EnterpriseSettings());
        }

        var email = configuration["BootstrapAdmin:Email"];
        var password = configuration["BootstrapAdmin:Password"];
        var fullName = configuration["BootstrapAdmin:FullName"];
        if (string.IsNullOrWhiteSpace(email) != string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Configure both BootstrapAdmin:Email and BootstrapAdmin:Password, or neither.");
        }

        if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password))
        {
            if (password.Length < 12)
            {
                throw new ValidationException("BootstrapAdmin:Password must be at least 12 characters.");
            }

            var normalizedEmail = email.Trim().ToLowerInvariant();
            if (!await dbContext.Users.AnyAsync(user => user.Email == normalizedEmail, cancellationToken))
            {
                var admin = new AppUser
                {
                    FullName = string.IsNullOrWhiteSpace(fullName) ? "Enterprise Administrator" : fullName.Trim(),
                    Email = normalizedEmail,
                    Role = UserRole.EnterpriseAdmin
                };
                admin.PasswordHash = new PasswordHasher<AppUser>().HashPassword(admin, password);
                dbContext.Users.Add(admin);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (configuration.GetValue<bool>("SampleData:Enabled"))
        {
            await SampleDataSeeder.SeedAsync(dbContext, configuration, cancellationToken);
        }

        await EnsureBillNotificationsAsync(dbContext, cancellationToken);
        await EnsureAdminNotificationsAsync(dbContext, cancellationToken);
    }

    private static async Task EnsureAdminNotificationsAsync(MdmsDbContext dbContext, CancellationToken cancellationToken)
    {
        var administrators = await dbContext.Users.AsNoTracking()
            .Where(user => user.IsActive
                && (user.Role == UserRole.ZoneAdmin || user.Role == UserRole.EnterpriseAdmin)
                && (user.Role != UserRole.ZoneAdmin || (user.Zone != null && user.Zone.IsActive)))
            .Select(user => new AdminRecipient(
                user.Id,
                user.Role,
                user.ZoneId,
                user.Zone == null ? null : user.Zone.Name))
            .ToListAsync(cancellationToken);
        if (administrators.Count == 0) return;

        var alerts = await dbContext.Alerts.AsNoTracking()
            .Where(alert => alert.Status != "Resolved")
            .OrderByDescending(alert => alert.CreatedAtUtc)
            .Select(alert => new AdminAlert(
                alert.Id,
                alert.Title,
                alert.Description,
                alert.Severity,
                alert.ZoneId ?? (alert.Meter == null ? null : alert.Meter.ZoneId),
                alert.Zone != null ? alert.Zone.Name : (alert.Meter == null ? "Organization" : alert.Meter.Zone.Name),
                alert.Meter == null ? "Zone-wide" : alert.Meter.SerialNumber,
                alert.CreatedAtUtc))
            .ToListAsync(cancellationToken);
        var adminIds = administrators.Select(admin => admin.Id).ToArray();
        var existing = await dbContext.Notifications.AsNoTracking()
            .Where(notification => adminIds.Contains(notification.UserId)
                && notification.RelatedEntityType != null
                && notification.RelatedEntityId != null)
            .Select(notification => new { notification.UserId, notification.RelatedEntityType, notification.RelatedEntityId })
            .ToListAsync(cancellationToken);
        var existingKeys = existing
            .Select(item => (item.UserId, item.RelatedEntityType!, item.RelatedEntityId!))
            .ToHashSet();

        foreach (var admin in administrators)
        {
            var relevantAlerts = alerts
                .Where(alert => admin.Role == UserRole.EnterpriseAdmin || alert.ZoneId == admin.ZoneId)
                .Take(5)
                .ToArray();
            if (relevantAlerts.Length == 0)
            {
                var noticeId = admin.Role == UserRole.EnterpriseAdmin
                    ? "organization-overview"
                    : $"zone-{admin.ZoneId:D}";
                if (existingKeys.Add((admin.Id, "AdminNotice", noticeId)))
                {
                    dbContext.Notifications.Add(new Notification
                    {
                        UserId = admin.Id,
                        Type = "Info",
                        Title = admin.Role == UserRole.EnterpriseAdmin ? "Organization notifications ready" : "Zone notifications ready",
                        Message = admin.Role == UserRole.EnterpriseAdmin
                            ? "Organization-wide service alerts will appear in this notification feed."
                            : $"Service alerts for {admin.ZoneName ?? "your zone"} will appear in this notification feed.",
                        RelatedEntityType = "AdminNotice",
                        RelatedEntityId = noticeId
                    });
                }
                continue;
            }

            foreach (var alert in relevantAlerts)
            {
                var relatedId = alert.Id.ToString();
                if (!existingKeys.Add((admin.Id, nameof(MeterAlert), relatedId))) continue;
                dbContext.Notifications.Add(new Notification
                {
                    UserId = admin.Id,
                    Type = alert.Severity == "Critical" ? "Usage" : "Service",
                    Title = alert.Title,
                    Message = $"{alert.Severity} alert in {alert.ZoneName} for meter {alert.MeterSerialNumber}. {alert.Description}".Trim(),
                    CreatedAtUtc = alert.CreatedAtUtc,
                    RelatedEntityType = nameof(MeterAlert),
                    RelatedEntityId = relatedId
                });
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureBillNotificationsAsync(MdmsDbContext dbContext, CancellationToken cancellationToken)
    {
        var pendingBills = await dbContext.Bills.AsNoTracking()
            .Where(bill => bill.Status != "Paid")
            .Select(bill => new
            {
                bill.Id,
                UserId = bill.Meter.OwnerId,
                bill.PeriodStart,
                bill.PeriodEnd,
                bill.DueDate,
                bill.AmountInr
            })
            .ToListAsync(cancellationToken);
        if (pendingBills.Count == 0) return;
        var billIds = pendingBills.Select(bill => bill.Id.ToString()).ToArray();
        var alreadyNotified = await dbContext.Notifications.AsNoTracking()
            .Where(notification => notification.RelatedEntityType == nameof(Bill)
                && billIds.Contains(notification.RelatedEntityId!))
            .Select(notification => notification.RelatedEntityId!)
            .ToHashSetAsync(cancellationToken);
        foreach (var bill in pendingBills.Where(bill => !alreadyNotified.Contains(bill.Id.ToString())))
        {
            dbContext.Notifications.Add(new Notification
            {
                UserId = bill.UserId,
                Type = "Billing",
                Title = bill.DueDate < DateOnly.FromDateTime(DateTime.UtcNow) ? "Bill payment overdue" : "Bill payment due",
                Message = $"Your bill for {bill.PeriodStart:dd MMM yyyy} to {bill.PeriodEnd:dd MMM yyyy} is ₹{bill.AmountInr:N2} and is due on {bill.DueDate:dd MMM yyyy}.",
                RelatedEntityType = nameof(Bill),
                RelatedEntityId = bill.Id.ToString()
            });
        }
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private sealed record AdminRecipient(Guid Id, UserRole Role, Guid? ZoneId, string? ZoneName);
    private sealed record AdminAlert(Guid Id, string Title, string Description, string Severity, Guid? ZoneId, string ZoneName, string MeterSerialNumber, DateTimeOffset CreatedAtUtc);
}
