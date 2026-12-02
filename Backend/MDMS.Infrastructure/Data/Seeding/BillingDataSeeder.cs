
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Infrastructure.Data.Seeding;

public static class BillingDataSeeder
{
    public static async Task SeedAsync(MDMSDbContext context)
    {
        if (await context.Bills.AnyAsync())
            return;

        var customers = await context.Users
            .Where(u => u.Role == "Customer")
            .OrderBy(u => u.Id)
            .ToListAsync();

        var bills = new List<Bill>();
        var billDays = new List<BillDay>();

        foreach (var customer in customers)
        {
            for (int month = 0; month < 12; month++)
            {
                var billingMonth = new DateTime(
                    DateTime.UtcNow.Year,
                    DateTime.UtcNow.Month,
                    1).AddMonths(-month);

                var dueDate = billingMonth.AddMonths(1).AddDays(5);

                string status = month == 0
                    ? "Pending"
                    : month == 1
                        ? "Overdue"
                        : "Paid";

                decimal amount = 800 + (customer.Id % 10) * 125;

                var bill = new Bill
                {
                    CustomerId = customer.Id,
                    BillingMonth = billingMonth,
                    TotalAmount = amount,
                    DueDate = dueDate,
                    Status = status,
                    CreatedAt = billingMonth.AddMonths(1)
                };

                bills.Add(bill);

                for (int day = 1; day <= 5; day++)
                {
                    billDays.Add(new BillDay
                    {
                        ReadingDate = billingMonth.AddDays(day - 1),
                        ReadingValue = 1000 + (customer.Id * 2) + day * 5,
                        Consumption = 5 + (day % 4),
                        Cost = amount / 5
                    });

                    // BillId is assigned after the bills are saved.
                }
            }
        }

        context.Bills.AddRange(bills);
        await context.SaveChangesAsync();

        foreach (var bill in bills)
        {
            for (int day = 1; day <= 5; day++)
            {
                context.BillDays.Add(new BillDay
                {
                    BillId = bill.Id,
                    ReadingDate = bill.BillingMonth.AddDays(day - 1),
                    ReadingValue = 1000 + (bill.CustomerId * 2) + day * 5,
                    Consumption = 5 + (day % 4),
                    Cost = bill.TotalAmount / 5
                });
            }
        }

        await context.SaveChangesAsync();

        var readings = new List<MeterReading>();

        for (int zoneId = 1; zoneId <= 4; zoneId++)
        {
            int customerId = 100 + ((zoneId - 1) * 12) + 1;

            var meter = await context.Meters
                .Where(m => m.CustomerId == customerId)
                .OrderBy(m => m.Id)
                .FirstAsync();

            for (int day = 0; day < 365; day++)
            {
                readings.Add(new MeterReading
                {
                    MeterId = meter.Id,
                    ReadingValue = 1000 + (day * 8),
                    ReadingTimestamp = DateTime.UtcNow.Date.AddDays(-day),
                    Source = "Automated",
                    Notes = "Daily sample reading"
                });
            }

            for (int hour = 0; hour < 24; hour++)
            {
                readings.Add(new MeterReading
                {
                    MeterId = meter.Id,
                    ReadingValue = 1000 + (hour * 2),
                    ReadingTimestamp = DateTime.UtcNow.Date.AddDays(-1).AddHours(hour),
                    Source = "Automated",
                    Notes = "Hourly sample reading"
                });
            }
        }

        context.MeterReadings.AddRange(readings);
        await context.SaveChangesAsync();
    }
}
