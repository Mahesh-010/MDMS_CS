using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Notifications;

public sealed class IndexModel : PageModel
{
    public string Filter { get; private set; } = "All";
    public IReadOnlyList<NotificationRecord> Notifications { get; private set; } = [];

    public void OnGet(string? filter)
    {
        Filter = filter is "Read" or "Unread" ? filter : "All";
        Notifications = EndUserDemoData.Notifications
            .Where(notification => Filter == "All" || (Filter == "Read") == notification.IsRead)
            .ToArray();
    }
}
