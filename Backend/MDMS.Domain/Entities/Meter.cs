
namespace MDMS.Domain.Entities;

public class Meter
{
    public int Id { get; set; }

    public string MeterNumber { get; set; } = string.Empty;

    public int CustomerId { get; set; }

    public int ZoneId { get; set; }

    public string Status { get; set; } = "Active";

    public decimal LastReading { get; set; }

    public DateTime InstalledDate { get; set; }

    public string TariffCategory { get; set; } = string.Empty;
}
