namespace MDMS.Domain.Entities;

public sealed class MeterAlert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ZoneId { get; set; }
    public Zone? Zone { get; set; }
    public Guid? MeterId { get; set; }
    public Meter? Meter { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Type { get; set; } = "Threshold";
    public string Severity { get; set; } = "Info";
    public string Status { get; set; } = "Open";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
