
namespace MDMS.Domain.Entities;

public class EnterpriseSettings
{
    public int Id { get; set; }

    public int DataRetentionPeriod { get; set; }

    public int AutoLogoutDuration { get; set; }

    public int AuditLogRetentionPeriod { get; set; }

    public string TimeZone { get; set; } = "Asia/Kolkata";

    public string DefaultLanguage { get; set; } = "English";

    public string Currency { get; set; } = "INR";

    public bool EmailNotificationsEnabled { get; set; }

    public bool SmsNotificationsEnabled { get; set; }
}
