
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Infrastructure.Data.Seeding;

public static class CoreDataSeeder
{
    public static async Task SeedAsync(MDMSDbContext context)
    {
        if (await context.Zones.AnyAsync())
            return;

        var zones = new List<Zone>();

        for (int i = 1; i <= 4; i++)
        {
            zones.Add(new Zone
            {
                Id = i,
                Name = $"Zone {i}",
                Location = new[] { "Bengaluru", "Mysuru", "Mangaluru", "Hubballi" }[i - 1],
                Pincode = new[] { "560001", "570001", "575001", "580001" }[i - 1],
                Description = $"MDMS service zone {i}",
                IsActive = true
            });
        }

        context.Zones.AddRange(zones);
        await context.SaveChangesAsync();

        var users = new List<User>();

        for (int zoneId = 1; zoneId <= 4; zoneId++)
        {
            users.Add(new User
            {
                Id = zoneId,
                FullName = $"Zone Admin {zoneId}",
                Email = $"admin{zoneId}@mdms.com",
                Phone = $"900000000{zoneId}",
                Role = "ZoneAdmin",
                ZoneId = zoneId,
                IsActive = true
            });

            for (int customer = 1; customer <= 12; customer++)
            {
                int userId = 100 + ((zoneId - 1) * 12) + customer;

                users.Add(new User
                {
                    Id = userId,
                    FullName = $"Customer {userId}",
                    Email = $"customer{userId}@mdms.com",
                    Phone = $"98{userId:00000000}",
                    Role = "Customer",
                    ZoneId = zoneId,
                    IsActive = true
                });
            }
        }

        context.Users.AddRange(users);
        await context.SaveChangesAsync();

        var meters = new List<Meter>();
        int meterId = 1001;

        for (int zoneId = 1; zoneId <= 4; zoneId++)
        {
            for (int customer = 1; customer <= 12; customer++)
            {
                int customerId = 100 + ((zoneId - 1) * 12) + customer;
                int meterCount = customer % 4 == 0 ? 2 : 1;

                for (int j = 0; j < meterCount; j++)
                {
                    meters.Add(new Meter
                    {
                        Id = meterId,
                        MeterNumber = $"MTR-{meterId}",
                        CustomerId = customerId,
                        ZoneId = zoneId,
                        Status = "Active",
                        LastReading = 1200 + (customer * 25) + (j * 100),
                        InstalledDate = DateTime.UtcNow.AddMonths(-18),
                        TariffCategory = customer % 2 == 0 ? "Residential" : "Commercial"
                    });

                    meterId++;
                }
            }
        }

        context.Meters.AddRange(meters);
        await context.SaveChangesAsync();

        foreach (var zone in zones)
            zone.AssignedAdminId = zone.Id;

        await context.SaveChangesAsync();

        await context.Database.ExecuteSqlRawAsync("""
    SELECT setval(pg_get_serial_sequence('"Zones"', 'Id'),
        (SELECT MAX("Id") FROM "Zones"));
    SELECT setval(pg_get_serial_sequence('"Users"', 'Id'),
        (SELECT MAX("Id") FROM "Users"));
    SELECT setval(pg_get_serial_sequence('"Meters"', 'Id'),
        (SELECT MAX("Id") FROM "Meters"));
    """);
    }
}