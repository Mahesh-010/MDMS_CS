namespace MDMS.Domain.Entities;

public sealed class EnterpriseSettings
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int DataRetentionDays { get; set; } = 365;
    public int AutoLogoutMinutes { get; set; } = 60;
    public int AuditLogRetentionDays { get; set; } = 365;
    public string TimeZone { get; set; } = "Asia/Kolkata";
    public string DefaultLanguage { get; set; } = "en-IN";
    public string Currency { get; set; } = "INR";
    public bool EmailNotificationsEnabled { get; set; } = true;
    public bool SmsNotificationsEnabled { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
}
