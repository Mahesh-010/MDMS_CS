namespace MDMS.Web.Models;

public sealed record BillRecord(
    string Number,
    string Period,
    DateOnly Issued,
    DateOnly Due,
    decimal Amount,
    string Status);

public sealed record NotificationRecord(
    string Title,
    string Message,
    string Category,
    DateTime CreatedAt,
    bool IsRead);

public sealed record MeterReadingRecord(
    DateOnly Date,
    string MeterNumber,
    string Reading,
    string Usage);

public static class EndUserDemoData
{
    public static IReadOnlyList<BillRecord> Bills { get; } =
    [
        new("INV-2026-011", "November 2026", new(2026, 11, 25), new(2026, 12, 10), 2460.00m, "Due"),
        new("INV-2026-010", "October 2026", new(2026, 10, 25), new(2026, 11, 10), 2235.00m, "Paid"),
        new("INV-2026-009", "September 2026", new(2026, 9, 25), new(2026, 10, 10), 2691.00m, "Paid"),
        new("INV-2026-008", "August 2026", new(2026, 8, 25), new(2026, 9, 10), 2124.00m, "Paid"),
        new("INV-2026-007", "July 2026", new(2026, 7, 25), new(2026, 8, 10), 1999.00m, "Paid"),
        new("INV-2026-006", "June 2026", new(2026, 6, 25), new(2026, 7, 10), 2398.00m, "Paid"),
        new("INV-2026-005", "May 2026", new(2026, 5, 25), new(2026, 6, 10), 2225.00m, "Paid"),
        new("INV-2026-004", "April 2026", new(2026, 4, 25), new(2026, 5, 10), 2108.00m, "Paid"),
        new("INV-2026-003", "March 2026", new(2026, 3, 25), new(2026, 4, 10), 2212.00m, "Paid"),
        new("INV-2026-002", "February 2026", new(2026, 2, 25), new(2026, 3, 10), 1938.00m, "Paid"),
        new("INV-2026-001", "January 2026", new(2026, 1, 25), new(2026, 2, 10), 2115.00m, "Paid"),
        new("INV-2025-012", "December 2025", new(2025, 12, 25), new(2026, 1, 10), 2058.00m, "Paid")
    ];

    public static IReadOnlyList<NotificationRecord> Notifications { get; } =
    [
        new("Your November bill is ready", "Your bill of ₹2,460.00 is due on 10 December.", "Billing", new(2026, 11, 25, 9, 15, 0), false),
        new("Usage is higher than usual", "Your usage this week is 12% above your average.", "Usage", new(2026, 11, 23, 14, 30, 0), false),
        new("Meter reading received", "A new reading was received from meter MT-2048.", "Meter", new(2026, 11, 20, 8, 0, 0), true),
        new("Payment received", "We received your October payment of ₹2,235.00.", "Billing", new(2026, 11, 3, 10, 5, 0), true)
    ];

    public static IReadOnlyList<int> MonthlyConsumption { get; } = [318, 286, 342, 301, 370, 329, 344, 309, 365, 334, 351, 326];

    public static IReadOnlyList<MeterReadingRecord> MeterReadings { get; } =
    [
        new(new(2026, 12, 2), "MT-2048", "18,746 kWh", "10.8 kWh"),
        new(new(2026, 12, 1), "MT-2048", "18,735 kWh", "11.2 kWh"),
        new(new(2026, 11, 30), "MT-2048", "18,724 kWh", "9.7 kWh")
    ];
}
