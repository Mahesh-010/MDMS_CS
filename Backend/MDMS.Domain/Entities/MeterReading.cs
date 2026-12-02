
namespace MDMS.Domain.Entities;

public class MeterReading
{
    public int Id { get; set; }

    public int MeterId { get; set; }

    public decimal ReadingValue { get; set; }

    public DateTime ReadingTimestamp { get; set; }

    public string Source { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;
}
