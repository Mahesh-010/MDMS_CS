namespace MDMS.Domain.Entities;

public sealed class MeterReading
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MeterId { get; set; }
    public Meter Meter { get; set; } = null!;
    public DateTimeOffset ReadAtUtc { get; set; }
    public decimal ReadingValue { get; set; }
    public decimal ConsumptionKwh { get; set; }
    public string Source { get; set; } = "SmartMeter";
    public string Notes { get; set; } = "";
}
