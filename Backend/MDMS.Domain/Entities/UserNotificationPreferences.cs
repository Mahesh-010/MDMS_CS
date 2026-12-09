namespace MDMS.Domain.Entities;

public sealed class UserNotificationPreferences
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public bool EmailEnabled { get; set; } = true;
    public bool SmsEnabled { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
