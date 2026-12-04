namespace MDMS.Domain.Entities;

public sealed class ImportJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid? ZoneId { get; set; }
    public Zone? Zone { get; set; }
    public string EntityType { get; set; } = "";
    public string FileName { get; set; } = "";
    public int TotalRows { get; set; }
    public int ValidRows { get; set; }
    public int ImportedRows { get; set; }
    public int ErrorRows { get; set; }
    public string Status { get; set; } = "Completed";
    public string Summary { get; set; } = "";
    public string RowResultsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
