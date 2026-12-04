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
        var migrationConnectionString = configuration.GetConnectionString("MDMS_Migrations");
        if (migrationConnectionString is not null)
        {
            dbContext.Database.SetConnectionString(migrationConnectionString);
        }

        await dbContext.Database.MigrateAsync(cancellationToken);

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
}
