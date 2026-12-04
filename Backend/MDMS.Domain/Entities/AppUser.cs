namespace MDMS.Domain.Entities;

public sealed class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSetupPending { get; set; }
    public int TokenVersion { get; set; } = 1;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAtUtc { get; set; }
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
    public Guid? ZoneId { get; set; }
    public Zone? Zone { get; set; }
    public UserNotificationPreferences? NotificationPreferences { get; set; }
    public ICollection<Meter> Meters { get; set; } = new List<Meter>();
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();
}
