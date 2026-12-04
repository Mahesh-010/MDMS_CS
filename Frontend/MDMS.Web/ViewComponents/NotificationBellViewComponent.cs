using MDMS.Web.Services.ApiClient;
using Microsoft.AspNetCore.Mvc;

namespace MDMS.Web.ViewComponents;

public sealed class NotificationBellViewComponent(
    NotificationsApiClient notificationsApi,
    ILogger<NotificationBellViewComponent> logger) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        var role = User.IsInRole("ZoneAdmin")
            ? "ZoneAdmin"
            : User.IsInRole("EnterpriseAdmin") ? "EnterpriseAdmin" : "EndUser";
        var viewAllUrl = role switch
        {
            "ZoneAdmin" => "/Zone/Alerts",
            "EnterpriseAdmin" => "/Enterprise/Alerts",
            _ => "/Notifications/Index"
        };
        var returnUrl = HttpContext.Request.PathBase + HttpContext.Request.Path + HttpContext.Request.QueryString;
        if (string.IsNullOrWhiteSpace(returnUrl)) returnUrl = viewAllUrl;

        var model = new NotificationBellViewModel([], 0, viewAllUrl, returnUrl);
        try
        {
            var result = await notificationsApi.GetAsync(
                unreadOnly: true,
                take: 5,
                cancellationToken: HttpContext.RequestAborted);
            model = new NotificationBellViewModel(result.Items, result.UnreadCount, viewAllUrl, returnUrl);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The notification bell could not load notifications for the current user.");
        }

        return View(model);
    }
}

public sealed record NotificationBellViewModel(
    IReadOnlyList<NotificationItem> Items,
    int UnreadCount,
    string ViewAllUrl,
    string ReturnUrl);
