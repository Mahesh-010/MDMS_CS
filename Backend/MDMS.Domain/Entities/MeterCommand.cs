namespace MDMS.Domain.Entities;

public sealed class MeterCommand
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MeterId { get; set; }
    public Meter Meter { get; set; } = null!;
    public Guid RequestedByUserId { get; set; }
    public AppUser RequestedByUser { get; set; } = null!;
    public string Command { get; set; } = "Sync";
    public string Status { get; set; } = "Queued";
    public DateTimeOffset RequestedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
}
