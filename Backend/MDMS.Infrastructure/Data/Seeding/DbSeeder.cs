
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Infrastructure.Data.Seeding;

public static class DbSeeder
{
    public static async Task SeedAsync(MDMSDbContext context)
    {
        await context.Database.MigrateAsync();

        await CoreDataSeeder.SeedAsync(context);
        await BillingDataSeeder.SeedAsync(context);
        await AlertNotificationSeeder.SeedAsync(context);
        await AdminDataSeeder.SeedAsync(context);
    }
}
