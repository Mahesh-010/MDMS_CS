using System.ComponentModel.DataAnnotations;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API;

internal static class SampleDataSeeder
{
    private const string LegacyCustomerEmail = "demo.customer@example.invalid";
    private const string LegacyMeterSerialNumber = "MDMS-DEMO-MNG-0001";
    private const string LegacyAlertTitle = "Sample meter usage review";
    private const string LegacyAuditAction = "SeedSampleData";
    private const string EmailDomain = "@customers.example.com";
    private const int MetersPerZone = 100;

    private static readonly ZoneProfile[] ZoneProfiles =
    [
        new("MNG-CENTRAL", "Mangalore", "Mangalore", null, 12.9141, 74.8560),
        new("UDU-CENTRAL", "Udupi", "Udupi", null, 13.3409, 74.7421),
        new("SURATHKAL", "Surathkal", "Surathkal", "MNG-NORTH", 13.0067, 74.7943),
        new("MULKI", "Mulki", "Mulki", "MNG-SOUTH", 13.0910, 74.7935)
    ];

    private static readonly CustomerProfile[] BaseProfiles =
    [
        new("Aarav Sharma", "MNG-CENTRAL", "Kadri"),
        new("Nisha Rao", "MNG-CENTRAL", "Bejai"),
        new("Karan Shetty", "MNG-CENTRAL", "Kankanady"),
        new("Meera Nair", "MNG-CENTRAL", "Balmatta"),
        new("Rohan Pai", "MNG-CENTRAL", "Bendoor"),
        new("Kavya Hegde", "MNG-CENTRAL", "Falnir"),
        new("Arjun Menon", "MNG-CENTRAL", "Surathkal Road"),
        new("Priya Kulkarni", "MNG-CENTRAL", "Kuloor"),
        new("Vikram Das", "UDU-CENTRAL", "Udupi"),
        new("Ananya Iyer", "UDU-CENTRAL", "Manipal"),
        new("Siddharth Bhat", "UDU-CENTRAL", "Kunjibettu"),
        new("Diya Kamath", "UDU-CENTRAL", "Brahmagiri"),
        new("Aditya Naik", "UDU-CENTRAL", "Ambalpady"),
        new("Sneha Rao", "UDU-CENTRAL", "Parkala"),
        new("Rahul Shetty", "UDU-CENTRAL", "Malpe"),
        new("Ishita Nair", "UDU-CENTRAL", "Kapu"),
        new("Dev Kulkarni", "SURATHKAL", "Surathkal"),
        new("Pooja Hegde", "SURATHKAL", "Kulayi"),
        new("Neel Menon", "SURATHKAL", "Panambur"),
        new("Tara Pai", "SURATHKAL", "NITK"),
        new("Sanjay Kumar", "SURATHKAL", "Hosabettu"),
        new("Asha Shetty", "SURATHKAL", "Thokur"),
        new("Naveen Rao", "SURATHKAL", "Mukka"),
        new("Riya Nair", "SURATHKAL", "Sasihithlu"),
        new("Mohan Bhat", "MULKI", "Mulki"),
        new("Leena Kamath", "MULKI", "Hejamady"),
        new("Ashwin Hegde", "MULKI", "Kinnigoli"),
        new("Sahana Rao", "MULKI", "Pakshikere"),
        new("Kabir Menon", "MULKI", "Karnad"),
        new("Maya Kulkarni", "MULKI", "Uchila")
    ];

    private static readonly string[] Areas =
    [
        "Kadri", "Bejai", "Kankanady", "Balmatta", "Bendoor", "Falnir", "Kuloor",
        "Manipal", "Kunjibettu", "Brahmagiri", "Ambalpady", "Parkala", "Malpe",
        "Kapu", "Kulayi", "Panambur", "Hosabettu", "Mukka", "Kinnigoli", "Karnad"
    ];

    private static readonly CustomerProfile[] Profiles = BuildProfiles();

    private static readonly ZoneAdminProfile[] ZoneAdmins =
    [
        new("Mangalore Zone Admin", "zoneadmin.mangalore@customers.example.com", "MNG-CENTRAL"),
        new("Udupi Zone Admin", "zoneadmin.udupi@customers.example.com", "UDU-CENTRAL"),
        new("Surathkal Zone Admin", "zoneadmin.surathkal@customers.example.com", "SURATHKAL"),
        new("Mulki Zone Admin", "zoneadmin.mulki@customers.example.com", "MULKI")
    ];

    private static readonly (int DaysAgo, decimal ConsumptionKwh)[] ReadingPattern =
    [
        (25, 8.420m),
        (21, 9.150m),
        (17, 10.275m),
        (13, 7.860m),
        (9, 11.340m),
        (5, 9.725m),
        (1, 8.930m)
    ];

    private static readonly string[] AlertTitles =
    [
        "High consumption trend",
        "Meter communication interruption",
        "Reading interval exceeded",
        "Consumption above weekly average",
        "Unusual reading variation",
        "Remote reading delayed",
        "Voltage variance detected",
        "Service inspection scheduled",
        "Meter communication restored",
        "Low consumption trend"
    ];

    private static CustomerProfile[] BuildProfiles()
    {
        var profiles = BaseProfiles.ToList();
        foreach (var zone in ZoneProfiles)
        {
            var zoneProfiles = BaseProfiles
                .Where(profile => profile.ZoneCode == zone.Code)
                .ToArray();
            var existingCount = zoneProfiles.Length;
            if (existingCount == 0)
            {
                throw new InvalidOperationException(
                    $"The sample data for {zone.Code} needs at least one customer profile.");
            }

            for (var zoneIndex = existingCount; zoneIndex < MetersPerZone; zoneIndex++)
            {
                var owner = zoneProfiles[(zoneIndex - existingCount) % zoneProfiles.Length];
                var area = Areas[zoneIndex % Areas.Length];
                profiles.Add(owner with { Area = area });
            }
        }

        return profiles.ToArray();
    }

    public static async Task SeedAsync(
        MdmsDbContext dbContext,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var password = configuration["SampleData:CustomerPassword"];
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
        {
            throw new ValidationException(
                "When SampleData:Enabled is true, configure SampleData:CustomerPassword with at least 12 characters.");
        }

        var knownZoneCodes = ZoneProfiles
            .SelectMany(zone => zone.LegacyCode is null
                ? [zone.Code]
                : new[] { zone.Code, zone.LegacyCode })
            .Append("BLR-CENTRAL")
            .ToArray();
        var zones = await dbContext.Zones
            .Where(zone => knownZoneCodes.Contains(zone.Code))
            .ToListAsync(cancellationToken);
        var zonesByCode = zones.ToDictionary(zone => zone.Code, StringComparer.Ordinal);
        foreach (var profile in ZoneProfiles)
        {
            if (!zonesByCode.TryGetValue(profile.Code, out var zone)
                && (profile.LegacyCode is null || !zonesByCode.TryGetValue(profile.LegacyCode, out zone)))
            {
                zone = new Zone
                {
                    Code = profile.Code,
                    Name = profile.Name,
                    City = profile.City,
                    State = "Karnataka",
                    Latitude = profile.Latitude,
                    Longitude = profile.Longitude
                };
                dbContext.Zones.Add(zone);
            }

            zonesByCode.Remove(zone.Code);
            zone.Code = profile.Code;
            zone.Name = profile.Name;
            zone.City = profile.City;
            zone.State = "Karnataka";
            zone.Latitude ??= profile.Latitude;
            zone.Longitude ??= profile.Longitude;
            zonesByCode[profile.Code] = zone;
            if (!zone.IsActive)
            {
                throw new InvalidOperationException(
                    $"The configured service zone {profile.Code} is inactive.");
            }
        }

        var customerEmails = Profiles.Select(GetEmail).ToArray();
        var serialNumbers = Enumerable.Range(0, Profiles.Length)
            .Select(GetSerialNumber)
            .ToArray();
        var customers = await dbContext.Users
            .Where(user => customerEmails.Contains(user.Email) || user.Email == LegacyCustomerEmail)
            .ToListAsync(cancellationToken);
        var customersByEmail = customers.ToDictionary(user => user.Email, StringComparer.OrdinalIgnoreCase);
        var meters = await dbContext.Meters
            .Where(meter => serialNumbers.Contains(meter.SerialNumber)
                || meter.SerialNumber == LegacyMeterSerialNumber)
            .ToListAsync(cancellationToken);
        var metersBySerialNumber = meters.ToDictionary(meter => meter.SerialNumber, StringComparer.Ordinal);
        var existingMeterIds = meters.Select(meter => meter.Id).ToArray();

        var readingDatesByMeter = existingMeterIds.Length == 0
            ? new Dictionary<Guid, HashSet<DateTimeOffset>>()
            : (await dbContext.MeterReadings
                .Where(reading => existingMeterIds.Contains(reading.MeterId))
                .Select(reading => new { reading.MeterId, reading.ReadAtUtc })
                .ToListAsync(cancellationToken))
            .GroupBy(reading => reading.MeterId)
            .ToDictionary(
                group => group.Key,
                group => group.Select(reading => reading.ReadAtUtc).ToHashSet());

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var periodEnd = new DateOnly(today.Year, today.Month, 1).AddDays(-1);
        var periodStart = new DateOnly(periodEnd.Year, periodEnd.Month, 1);
        var metersWithBills = existingMeterIds.Length == 0
            ? new HashSet<Guid>()
            : (await dbContext.Bills
                .Where(bill => existingMeterIds.Contains(bill.MeterId)
                    && bill.PeriodStart == periodStart
                    && bill.PeriodEnd == periodEnd)
                .Select(bill => bill.MeterId)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var alertTitles = AlertTitles.Append(LegacyAlertTitle).ToArray();
        List<MeterAlert> alerts = existingMeterIds.Length == 0
            ? []
            : await dbContext.Alerts
                .Where(alert => alert.MeterId != null
                    && existingMeterIds.Contains(alert.MeterId.Value)
                    && alertTitles.Contains(alert.Title))
                .ToListAsync(cancellationToken);
        var normalizeAlertStatuses = !await dbContext.AuditLogs.AnyAsync(
            log => log.Action == "ReconcileStatuses"
                && log.EntityType == nameof(MeterAlert),
            cancellationToken);

        var hasher = new PasswordHasher<AppUser>();
        for (var index = 0; index < Profiles.Length; index++)
        {
            var profile = Profiles[index];
            var email = GetEmail(profile);
            customersByEmail.TryGetValue(email, out var customer);
            if (index == 0 && customersByEmail.TryGetValue(LegacyCustomerEmail, out var legacyCustomer))
            {
                if (customer is not null && customer.Id != legacyCustomer.Id)
                {
                    throw new InvalidOperationException(
                        "The existing customer account conflicts with the configured Mangaluru records.");
                }

                customer ??= legacyCustomer;
            }

            if (customer is null)
            {
                customer = new AppUser
                {
                    FullName = profile.FullName,
                    Email = email,
                    Role = UserRole.EndUser
                };
                customer.PasswordHash = hasher.HashPassword(customer, password);
                dbContext.Users.Add(customer);
                customersByEmail.Add(email, customer);
            }
            else if (customer.Role != UserRole.EndUser)
            {
                throw new InvalidOperationException(
                    $"The configured customer account {email} is already assigned to another role.");
            }
            else if (customer.Email == LegacyCustomerEmail)
            {
                customer.Email = email;
                customer.FullName = profile.FullName;
                customersByEmail.Remove(LegacyCustomerEmail);
                customersByEmail[email] = customer;
            }

            var serialNumber = GetSerialNumber(index);
            metersBySerialNumber.TryGetValue(serialNumber, out var meter);
            if (index == 0 && metersBySerialNumber.TryGetValue(LegacyMeterSerialNumber, out var legacyMeter))
            {
                if (meter is not null && meter.Id != legacyMeter.Id)
                {
                    throw new InvalidOperationException(
                        "The existing meter record conflicts with the configured Mangaluru records.");
                }

                meter ??= legacyMeter;
            }

            var zone = zonesByCode[profile.ZoneCode];
            var status = GetMeterStatus(index);
            var installedOn = today.AddMonths(-(6 + index % 30));
            if (meter is null)
            {
                meter = new Meter
                {
                    SerialNumber = serialNumber,
                    OwnerId = customer.Id,
                    ZoneId = zone.Id,
                    Address = GetAddress(profile, zone, index),
                    Status = status,
                    InstalledOn = installedOn
                };
                dbContext.Meters.Add(meter);
                metersBySerialNumber.Add(serialNumber, meter);
            }
            else if (meter.OwnerId != customer.Id)
            {
                throw new InvalidOperationException(
                    $"Meter {serialNumber} is already assigned to a different customer.");
            }
            else if (meter.SerialNumber == LegacyMeterSerialNumber
                || meter.ZoneId != zone.Id)
            {
                if (meter.SerialNumber == LegacyMeterSerialNumber)
                {
                    meter.SerialNumber = serialNumber;
                    meter.Status = status;
                    meter.InstalledOn = installedOn;
                    metersBySerialNumber.Remove(LegacyMeterSerialNumber);
                    metersBySerialNumber[serialNumber] = meter;
                }

                meter.ZoneId = zone.Id;
                meter.Address = GetAddress(profile, zone, index);
            }

            if (!readingDatesByMeter.TryGetValue(meter.Id, out var existingReadingDates))
            {
                existingReadingDates = [];
                readingDatesByMeter.Add(meter.Id, existingReadingDates);
            }

            for (var monthOffset = -11; monthOffset <= 0; monthOffset++)
            {
                var monthStart = new DateOnly(today.Year, today.Month, 1).AddMonths(monthOffset);
                var daysInMonth = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
                for (var readingDay = 1; readingDay <= daysInMonth; readingDay++)
                {
                    if (monthStart.Year == today.Year
                        && monthStart.Month == today.Month
                        && readingDay > today.Day)
                    {
                        continue;
                    }

                    var readAtUtc = new DateTimeOffset(
                        monthStart.AddDays(readingDay - 1).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));
                    if (existingReadingDates.Add(readAtUtc))
                    {
                        dbContext.MeterReadings.Add(new MeterReading
                        {
                            MeterId = meter.Id,
                            ReadAtUtc = readAtUtc,
                            ConsumptionKwh = GetConsumption(
                                ReadingPattern[(readingDay + index) % ReadingPattern.Length].ConsumptionKwh,
                                index,
                                monthOffset)
                        });
                    }
                }
            }

            if (index == 0)
            {
                for (var hour = 0; hour < 24; hour++)
                {
                    var hourlyReadAt = new DateTimeOffset(today.ToDateTime(new TimeOnly(hour, 0), DateTimeKind.Utc));
                    if (existingReadingDates.Add(hourlyReadAt))
                    {
                        dbContext.MeterReadings.Add(new MeterReading
                        {
                            MeterId = meter.Id,
                            ReadAtUtc = hourlyReadAt,
                            ReadingValue = 18000m + hour * 1.2m,
                            ConsumptionKwh = 1.2m,
                            Notes = "Seeded hourly sample"
                        });
                    }
                }
            }

            if (metersWithBills.Add(meter.Id))
            {
                var dueDateOffset = (index % 5) switch
                {
                    0 => -14,
                    1 => -3,
                    _ => 10
                };
                var statusForBill = (index % 5) switch
                {
                    0 => "Paid",
                    1 => "Overdue",
                    _ => "Pending"
                };
                var totalConsumption = ReadingPattern.Sum(reading =>
                    GetConsumption(reading.ConsumptionKwh, index, 0));
                var ratePerKwh = 24m + index % 8 * 1.25m;
                dbContext.Bills.Add(new Bill
                {
                    MeterId = meter.Id,
                    PeriodStart = periodStart,
                    PeriodEnd = periodEnd,
                    DueDate = today.AddDays(dueDateOffset),
                    PaidOn = statusForBill == "Paid" ? today.AddDays(dueDateOffset - 3) : null,
                    AmountInr = decimal.Round(totalConsumption * ratePerKwh, 2),
                    Status = statusForBill
                });
            }

            if (index % 3 == 0)
            {
                var alertTitle = AlertTitles[index % AlertTitles.Length];
                var existingAlert = alerts.FirstOrDefault(alert =>
                    alert.MeterId == meter.Id
                    && (alert.Title == alertTitle
                        || (index == 0 && alert.Title == LegacyAlertTitle)));
                if (existingAlert is null)
                {
                    var alert = new MeterAlert
                    {
                        MeterId = meter.Id,
                        Title = alertTitle,
                        Severity = GetAlertSeverity(index),
                        Status = GetAlertStatus(index)
                    };
                    dbContext.Alerts.Add(alert);
                    alerts.Add(alert);
                }
                else
                {
                    if (normalizeAlertStatuses)
                    {
                        existingAlert.Status = GetAlertStatus(index);
                    }

                    if (existingAlert.Title == LegacyAlertTitle)
                    {
                        existingAlert.Title = alertTitle;
                        existingAlert.Severity = GetAlertSeverity(index);
                    }
                }
            }
        }

        var firstMeterId = GetSerialNumber(0);
        var firstMeter = metersBySerialNumber[firstMeterId];
        var firstMeterIdText = firstMeter.Id.ToString();
        var seedAudit = await dbContext.AuditLogs
            .SingleOrDefaultAsync(log =>
                (log.Action == LegacyAuditAction
                    && log.EntityId == firstMeterIdText)
                || (log.Action == "Import"
                    && log.EntityType == nameof(Meter)
                    && log.EntityId == firstMeterIdText),
                cancellationToken);
        if (seedAudit is null)
        {
            dbContext.AuditLogs.Add(new AuditLog
            {
                Action = "Import",
                EntityType = nameof(Meter),
                EntityId = firstMeterIdText
            });
        }
        else
        {
            seedAudit.Action = "Import";
            seedAudit.EntityType = nameof(Meter);
        }

        if (normalizeAlertStatuses)
        {
            dbContext.AuditLogs.Add(new AuditLog
            {
                Action = "ReconcileStatuses",
                EntityType = nameof(MeterAlert),
                EntityId = firstMeterIdText
            });
        }

        var targetZoneCodes = ZoneProfiles.Select(zone => zone.Code).ToHashSet(StringComparer.Ordinal);
        foreach (var zone in zones.Where(zone => !targetZoneCodes.Contains(zone.Code)).ToArray())
        {
            if (await dbContext.Meters.AnyAsync(
                    meter => meter.ZoneId == zone.Id && !serialNumbers.Contains(meter.SerialNumber),
                    cancellationToken))
            {
                throw new InvalidOperationException(
                    $"The retired zone {zone.Code} still has meters that are not in the configured sample set.");
            }

            var zoneAdmins = await dbContext.Users
                .Where(user => user.ZoneId == zone.Id && user.Role == UserRole.ZoneAdmin)
                .ToListAsync(cancellationToken);
            foreach (var zoneAdmin in zoneAdmins)
            {
                zoneAdmin.ZoneId = zonesByCode["MNG-CENTRAL"].Id;
            }

            dbContext.Zones.Remove(zone);
        }

        foreach (var profile in ZoneAdmins)
        {
            var admin = await dbContext.Users
                .SingleOrDefaultAsync(user => user.Email == profile.Email, cancellationToken);
            if (admin is null)
            {
                admin = new AppUser
                {
                    FullName = profile.FullName,
                    Email = profile.Email,
                    Role = UserRole.ZoneAdmin,
                    ZoneId = zonesByCode[profile.ZoneCode].Id
                };
                admin.PasswordHash = hasher.HashPassword(admin, password);
                dbContext.Users.Add(admin);
            }
            else if (admin.Role != UserRole.ZoneAdmin)
            {
                throw new InvalidOperationException(
                    $"The configured zone administrator account {profile.Email} is already assigned to another role.");
            }
            else
            {
                admin.FullName = profile.FullName;
                admin.ZoneId = zonesByCode[profile.ZoneCode].Id;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static string GetEmail(CustomerProfile profile) =>
        $"{profile.FullName.ToLowerInvariant().Replace(' ', '.').Replace("'", "")}{EmailDomain}";

    private static string GetSerialNumber(int index) => $"MNG-2026-{1001 + index:D5}";

    private static string GetAddress(CustomerProfile profile, Zone zone, int index) =>
        $"{10 + index} {profile.Area} Road, {zone.City}, {zone.State}";

    private static string GetMeterStatus(int index) => index switch
    {
        9 or 21 => "Pending",
        14 or 27 => "Deactivated",
        _ => "Active"
    };

    private static decimal GetConsumption(decimal baseConsumption, int index, int monthOffset)
    {
        var scale = (85 + index % 9 * 4) / 100m;
        var monthScale = (90 + (monthOffset + 11) % 7 * 3) / 100m;
        return decimal.Round(baseConsumption * scale * monthScale, 3);
    }

    private static string GetAlertSeverity(int index) => (index % 4) switch
    {
        0 => "Critical",
        2 => "Warning",
        _ => "Info"
    };

    private static string GetAlertStatus(int index) => (index / 3 % 3) switch
    {
        0 => "Open",
        1 => "Investigating",
        _ => "Resolved"
    };

    private sealed record ZoneProfile(string Code, string Name, string City, string? LegacyCode, double Latitude, double Longitude);

    private sealed record CustomerProfile(string FullName, string ZoneCode, string Area);

    private sealed record ZoneAdminProfile(string FullName, string Email, string ZoneCode);
}
