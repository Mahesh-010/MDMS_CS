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
    }
}
