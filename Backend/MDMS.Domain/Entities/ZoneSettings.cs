namespace MDMS.Domain.Entities;

public sealed class ZoneSettings
{
    public Guid ZoneId { get; set; }
    public Zone Zone { get; set; } = null!;
    public int HighConsumptionKwh { get; set; } = 450;
    public int LowConsumptionKwh { get; set; } = 15;
    public int ReadingFrequencyHours { get; set; } = 6;
    public int InactiveMeterDays { get; set; } = 30;
    public bool EmailNotifications { get; set; } = true;
    public bool SmsNotifications { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
}
