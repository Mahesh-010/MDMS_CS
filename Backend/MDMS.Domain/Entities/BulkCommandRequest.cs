namespace MDMS.Domain.Entities;

public sealed class BulkCommandRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RequestedByUserId { get; set; }
    public AppUser RequestedByUser { get; set; } = null!;
    public string Command { get; set; } = "Ping Meter";
    public string Status { get; set; } = "Pending";
    public int TotalCommands { get; set; }
    public int SucceededCommands { get; set; }
    public int FailedCommands { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public ICollection<MeterCommand> Commands { get; set; } = [];
}
