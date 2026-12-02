namespace MDMS.Domain.Entities;

public sealed class MeterAlert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? MeterId { get; set; }
    public Meter? Meter { get; set; }
    public string Title { get; set; } = "";
    public string Severity { get; set; } = "Info";
    public string Status { get; set; } = "Open";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
