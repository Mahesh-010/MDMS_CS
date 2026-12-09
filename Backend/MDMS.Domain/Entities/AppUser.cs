namespace MDMS.Domain.Entities;

public sealed class AppUser : Microsoft.AspNetCore.Identity.IdentityUser<Guid>
{
    public AppUser() => PasswordHash = string.Empty;

    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSetupPending { get; set; }
    public int TokenVersion { get; set; } = 1;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAtUtc { get; set; }
    public Guid VersionStamp { get; set; } = Guid.NewGuid();
    public Guid? ZoneId { get; set; }
    public Zone? Zone { get; set; }
    public UserNotificationPreferences? NotificationPreferences { get; set; }
    public ICollection<Meter> Meters { get; set; } = new List<Meter>();
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();
}
