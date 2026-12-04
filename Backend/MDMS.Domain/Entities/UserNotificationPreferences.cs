
namespace MDMS.Domain.Entities;

public class UserNotificationPreferences
{
    public int Id { get; set; }

    public int UserId { get; set; }

    public bool EmailEnabled { get; set; }

    public bool SmsEnabled { get; set; }
}
