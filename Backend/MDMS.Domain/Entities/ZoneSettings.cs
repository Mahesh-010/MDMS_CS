
namespace MDMS.Domain.Entities;

public class ZoneSettings
{
    public int Id { get; set; }

    public int ZoneId { get; set; }

    public decimal HighConsumptionThreshold { get; set; }

    public decimal LowConsumptionThreshold { get; set; }

    public int AbnormalReadingFrequency { get; set; }

    public int InactiveMeterDuration { get; set; }

    public bool EmailNotificationsEnabled { get; set; }

    public bool SmsNotificationsEnabled { get; set; }
}
