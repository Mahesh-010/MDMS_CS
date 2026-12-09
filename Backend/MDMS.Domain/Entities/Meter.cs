namespace MDMS.Domain.Entities;

public sealed class Meter
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string SerialNumber { get; set; } = "";
    public Guid OwnerId { get; set; }
    public AppUser Owner { get; set; } = null!;
    public Guid ZoneId { get; set; }
    public Zone Zone { get; set; } = null!;
    public string Address { get; set; } = "";
    public string Status { get; set; } = "Active";
    public string TariffCategory { get; set; } = "Residential";
    public DateOnly InstalledOn { get; set; }
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
    public ICollection<MeterReading> Readings { get; set; } = new List<MeterReading>();
    public ICollection<Bill> Bills { get; set; } = new List<Bill>();
}
