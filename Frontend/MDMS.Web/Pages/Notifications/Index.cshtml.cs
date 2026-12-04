using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Notifications;

public sealed class IndexModel(IHttpClientFactory clients, ILogger<IndexModel> logger) : PageModel
{
    public string Filter { get; private set; } = "All";
    public IReadOnlyList<NotificationEntry> Notifications { get; private set; } = [];
    public int UnreadCount { get; private set; }
    public string? PageError { get; private set; }
    public string? SuccessNotice { get; private set; }

    public async Task OnGetAsync(string? filter, string? notice, CancellationToken ct)
    {
        Filter = filter is "Read" or "Unread" ? filter : "All";
        SuccessNotice = notice == "read" ? "Notification marked as read." : null;
        try
        {
            using var client = ApiClient();
            var unread = Filter == "All" ? "" : $"?unread={(Filter == "Unread" ? "true" : "false")}";
            var page = await client.GetFromJsonAsync<NotificationPage>("api/notifications" + unread, ct);
            Notifications = page?.Items ?? [];
            UnreadCount = page?.UnreadCount ?? 0;
        }
        catch (HttpRequestException ex) { logger.LogError(ex, "Could not load notifications."); PageError = "Notifications are temporarily unavailable."; }
    }

    public async Task<IActionResult> OnPostMarkReadAsync(Guid id, string? filter, string? returnUrl, CancellationToken ct)
    {
        using var client = ApiClient();
        using var response = await client.PatchAsync($"api/notifications/{id}/read", null, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return await SignInAgain();
        if (!response.IsSuccessStatusCode) { await OnGetAsync(filter, null, ct); PageError = "The notification could not be updated."; return Page(); }
        return RedirectAfterNotificationAction(returnUrl, filter, "read");
    }

    public async Task<IActionResult> OnPostMarkAllReadAsync(string? filter, string? returnUrl, CancellationToken ct)
    {
        using var client = ApiClient();
        using var response = await client.PostAsync("api/notifications/read-all", null, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return await SignInAgain();
        if (!response.IsSuccessStatusCode) { await OnGetAsync(filter, null, ct); PageError = "Notifications could not be updated."; return Page(); }
        return RedirectAfterNotificationAction(returnUrl, filter, null);
    }

    private IActionResult RedirectAfterNotificationAction(string? returnUrl, string? filter, string? notice)
    {
        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
        if (User.IsInRole("ZoneAdmin")) return RedirectToPage("/Zone/Alerts");
        if (User.IsInRole("EnterpriseAdmin")) return RedirectToPage("/Enterprise/Alerts");
        return RedirectToPage(new { filter, notice });
    }

    private HttpClient ApiClient()
    {
        var client = clients.CreateClient("MdmsApi");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", User.FindFirst("mdms:access_token")?.Value);
        return client;
    }
    private async Task<IActionResult> SignInAgain() { await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); return RedirectToPage("/Auth/Login"); }
    public sealed record NotificationPage(IReadOnlyList<NotificationEntry> Items, int TotalCount, int UnreadCount, int Page, int PageSize);
    public sealed record NotificationEntry(Guid Id, string Title, string Message, string Type, bool IsRead, DateTimeOffset CreatedAtUtc, string? RelatedEntityType, string? RelatedEntityId);
}
