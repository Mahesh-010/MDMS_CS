namespace MDMS.Domain.Entities;

public sealed class MeterCommand
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MeterId { get; set; }
    public Meter Meter { get; set; } = null!;
    public Guid BulkCommandRequestId { get; set; }
    public BulkCommandRequest BulkCommandRequest { get; set; } = null!;
    public Guid RequestedByUserId { get; set; }
    public AppUser RequestedByUser { get; set; } = null!;
    public string Command { get; set; } = "Ping Meter";
    public string Status { get; set; } = "Pending";
    public int AttemptCount { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
}
