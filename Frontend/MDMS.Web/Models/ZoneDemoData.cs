namespace MDMS.Web.Models;

public sealed record ZoneMeterRecord(
    string Id,
    string OwnerId,
    string Owner,
    string Address,
    string Status,
    DateOnly InstalledOn,
    string Tariff,
    int LastReading,
    DateTime LastReadAt,
    int MonthUsage);

public sealed record ZoneCustomerRecord(
    string Id,
    string Name,
    string Email,
    string Phone,
    string Status);

public sealed record ZoneAlertRecord(
    string Id,
    string MeterId,
    string Title,
    string Customer,
    string Severity,
    string Status,
    DateTime CreatedAt);

public sealed record ZoneUsageRecord(string Period, int Current, int Previous);

public sealed record ZoneSettingsRecord(
    int HighConsumptionKwh,
    int LowConsumptionKwh,
    int ReadingFrequencyHours,
    int InactiveMeterDays,
    bool EmailNotifications,
    bool SmsNotifications);

public static class ZoneDemoData
{
    public const string ZoneName = "Mangaluru Central";

    public static IReadOnlyList<ZoneMeterRecord> Meters { get; } =
    [
        new("MT-2048", "CUS-1001", "Aarav Sharma", "12, Kankanady, Mangaluru", "Active", new(2023, 5, 14), "Domestic - Urban", 18746, new(2026, 12, 2, 8, 15, 0), 326),
        new("MT-2051", "CUS-1002", "Ananya Rao", "8, Bejai, Mangaluru", "Active", new(2022, 11, 3), "Domestic - Urban", 22418, new(2026, 12, 2, 8, 12, 0), 289),
        new("MT-2059", "CUS-1003", "Vikram Shetty", "41, Kadri, Mangaluru", "Active", new(2024, 2, 22), "Commercial", 39105, new(2026, 12, 2, 7, 58, 0), 612),
        new("MT-2064", "CUS-1004", "Diya Bhat", "6, Falnir, Mangaluru", "Deactivated", new(2021, 8, 9), "Domestic - Urban", 15208, new(2026, 11, 27, 16, 40, 0), 0),
        new("MT-2072", "CUS-1005", "Rohan Poojary", "19, Derebail, Mangaluru", "Active", new(2023, 9, 18), "Domestic - Rural", 12682, new(2026, 12, 2, 8, 2, 0), 241),
        new("MT-2078", "CUS-1001", "Aarav Sharma", "12, Kankanady, Mangaluru", "Active", new(2025, 1, 11), "Domestic - Urban", 8643, new(2026, 12, 2, 8, 11, 0), 198),
        new("MT-2083", "CUS-1006", "Meera Acharya", "3, Valencia, Mangaluru", "Pending", new(2026, 11, 24), "Domestic - Urban", 0, new(2026, 11, 24, 10, 0, 0), 0),
        new("MT-2091", "CUS-1007", "Nikhil Kamath", "22, Urwa, Mangaluru", "Active", new(2022, 4, 7), "Commercial", 28317, new(2026, 12, 2, 7, 45, 0), 478)
    ];

    public static IReadOnlyList<ZoneCustomerRecord> Customers { get; } =
    [
        new("CUS-1001", "Aarav Sharma", "aarav.sharma@example.in", "+91 98765 43210", "Active"),
        new("CUS-1002", "Ananya Rao", "ananya.rao@example.in", "+91 98450 12345", "Active"),
        new("CUS-1003", "Vikram Shetty", "vikram.shetty@example.in", "+91 99801 45678", "Active"),
        new("CUS-1004", "Diya Bhat", "diya.bhat@example.in", "+91 99002 76543", "Active"),
        new("CUS-1005", "Rohan Poojary", "rohan.poojary@example.in", "+91 98442 67890", "Active"),
        new("CUS-1006", "Meera Acharya", "meera.acharya@example.in", "+91 99001 23456", "Pending"),
        new("CUS-1007", "Nikhil Kamath", "nikhil.kamath@example.in", "+91 98800 11223", "Active")
    ];

    public static IReadOnlyList<ZoneAlertRecord> Alerts { get; } =
    [
        new("ALT-4318", "MT-2059", "High consumption detected", "Vikram Shetty", "Critical", "Open", new(2026, 12, 2, 9, 12, 0)),
        new("ALT-4315", "MT-2072", "Consumption above weekly average", "Rohan Poojary", "Warning", "Investigating", new(2026, 12, 2, 8, 48, 0)),
        new("ALT-4309", "MT-2064", "No reading received", "Diya Bhat", "Warning", "Open", new(2026, 12, 1, 17, 30, 0)),
        new("ALT-4292", "MT-2051", "Meter communication restored", "Ananya Rao", "Info", "Resolved", new(2026, 12, 1, 12, 5, 0)),
        new("ALT-4277", "MT-2048", "Unusual reading variation", "Aarav Sharma", "Critical", "Investigating", new(2026, 11, 30, 14, 22, 0)),
        new("ALT-4264", "MT-2083", "Meter installation pending activation", "Meera Acharya", "Info", "Open", new(2026, 11, 29, 10, 15, 0))
    ];

    public static IReadOnlyList<ZoneUsageRecord> WeeklyUsage { get; } =
    [
        new("Mon", 142, 135), new("Tue", 156, 149), new("Wed", 138, 144),
        new("Thu", 171, 158), new("Fri", 164, 151), new("Sat", 192, 177), new("Sun", 176, 169)
    ];

    public static IReadOnlyList<ZoneUsageRecord> MonthlyUsage { get; } =
    [
        new("Week 1", 1082, 1014), new("Week 2", 1124, 1092), new("Week 3", 1198, 1137),
        new("Week 4", 1066, 1111), new("Week 5", 352, 319)
    ];

    public static ZoneSettingsRecord Settings { get; } = new(450, 15, 6, 30, true, false);

    public static IReadOnlyList<ZoneUsageRecord> UsageFor(string meterId)
    {
        var meterOffset = meterId.Sum(character => character) % 8;
        return WeeklyUsage.Select((point, index) => point with
        {
            Current = Math.Max(12, point.Current - index * 6 + meterOffset),
            Previous = Math.Max(10, point.Previous - index * 5)
        }).ToArray();
    }
}
