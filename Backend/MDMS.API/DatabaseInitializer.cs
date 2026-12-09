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
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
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

        await EnsureIdentityRolesAsync(roleManager);
        await SynchronizeIdentityAccountsAsync(dbContext, userManager);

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
                    UserName = normalizedEmail,
                    Role = UserRole.EnterpriseAdmin
                };
                var created = await userManager.CreateAsync(admin, password);
                if (!created.Succeeded)
                    throw new InvalidOperationException("The bootstrap administrator could not be created: " + string.Join("; ", created.Errors.Select(error => error.Code)));
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        if (configuration.GetValue<bool>("SampleData:Enabled"))
        {
            await SampleDataSeeder.SeedAsync(dbContext, configuration, cancellationToken);
        }

        await SynchronizeIdentityAccountsAsync(dbContext, userManager);

        await EnsureBillNotificationsAsync(dbContext, cancellationToken);
        await EnsureAdminNotificationsAsync(dbContext, cancellationToken);
    }

    private static async Task EnsureIdentityRolesAsync(RoleManager<IdentityRole<Guid>> roles)
    {
        foreach (var roleName in Enum.GetNames<UserRole>())
        {
            if (await roles.RoleExistsAsync(roleName)) continue;
            var result = await roles.CreateAsync(new IdentityRole<Guid>(roleName));
            if (!result.Succeeded)
                throw new InvalidOperationException($"The Identity role '{roleName}' could not be created: " + string.Join("; ", result.Errors.Select(error => error.Code)));
        }
    }

    private static async Task SynchronizeIdentityAccountsAsync(MdmsDbContext dbContext, UserManager<AppUser> users)
    {
        var accounts = await dbContext.Users.ToListAsync();
        foreach (var user in accounts)
        {
            var needsIdentityFields = string.IsNullOrWhiteSpace(user.UserName)
                || string.IsNullOrWhiteSpace(user.NormalizedUserName)
                || string.IsNullOrWhiteSpace(user.NormalizedEmail)
                || string.IsNullOrWhiteSpace(user.SecurityStamp)
                || string.IsNullOrWhiteSpace(user.ConcurrencyStamp);
            if (needsIdentityFields)
            {
                user.UserName ??= user.Email;
                if (string.IsNullOrWhiteSpace(user.UserName)) user.UserName = user.Email;
                user.SecurityStamp ??= Guid.NewGuid().ToString("N");
                user.ConcurrencyStamp ??= Guid.NewGuid().ToString("N");
                var updated = await users.UpdateAsync(user);
                if (!updated.Succeeded)
                    throw new InvalidOperationException($"Identity metadata for account {user.Id} could not be initialized: " + string.Join("; ", updated.Errors.Select(error => error.Code)));
            }

            var expectedRole = user.Role.ToString();
            var assignedRoles = await users.GetRolesAsync(user);
            foreach (var staleRole in assignedRoles.Where(role => !string.Equals(role, expectedRole, StringComparison.Ordinal)))
            {
                var removed = await users.RemoveFromRoleAsync(user, staleRole);
                if (!removed.Succeeded)
                    throw new InvalidOperationException($"A stale Identity role could not be removed from account {user.Id}.");
            }
            if (!assignedRoles.Contains(expectedRole, StringComparer.Ordinal))
            {
                var added = await users.AddToRoleAsync(user, expectedRole);
                if (!added.Succeeded)
                    throw new InvalidOperationException($"Identity role '{expectedRole}' could not be assigned to account {user.Id}.");
            }
        }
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
