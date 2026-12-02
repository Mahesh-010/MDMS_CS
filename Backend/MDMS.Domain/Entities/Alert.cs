
namespace MDMS.Domain.Entities;

public class Alert
{
    public int Id { get; set; }

    public int ZoneId { get; set; }

    public int? MeterId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    public string Severity { get; set; } = "Warning";

    public string Status { get; set; } = "Open";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
