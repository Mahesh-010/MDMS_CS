using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class AlertsModel(
    IHttpClientFactory httpClientFactory,
    ILogger<AlertsModel> logger) : PageModel
{
    [BindProperty]
    public string AlertStatus { get; set; } = "";

    public string Severity { get; private set; } = "All";
    public string Status { get; private set; } = "All";
    public IReadOnlyList<AlertEntry> Alerts { get; private set; } = [];
    public string? PageError { get; private set; }
    public string? SuccessNotice { get; private set; }
    public string ZoneName { get; private set; } = "assigned zone";

    public async Task OnGetAsync(
        string? severity,
        string? status,
        string? notice,
        CancellationToken cancellationToken)
    {
        Severity = severity is "Critical" or "Warning" or "Info" ? severity : "All";
        Status = status is "Open" or "Investigating" or "Resolved" ? status : "All";
        SuccessNotice = notice == "updated" ? "Alert status updated." : null;

        try
        {
            using var client = CreateApiClient();
            var alerts = await client.GetFromJsonAsync<List<AlertEntry>>("api/alerts", cancellationToken)
                ?? throw new JsonException("The alert response was empty.");
            Alerts = alerts
                .Where(alert => Severity == "All" || alert.Severity == Severity)
                .Where(alert => Status == "All" || alert.Status == Status)
                .OrderByDescending(alert => alert.CreatedAtUtc)
                .ToArray();
            if (User.IsInRole("ZoneAdmin"))
            {
                ZoneName = User.FindFirst("zone_name")?.Value ?? "assigned zone";
            }
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not load zone alerts.");
            PageError = "Alert records are temporarily unavailable.";
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid zone alert data.");
            PageError = "Alert records are temporarily unavailable.";
        }
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(
        Guid id,
        string severity,
        string status,
        CancellationToken cancellationToken)
    {
        using var client = CreateApiClient();
        using var response = await client.PatchAsJsonAsync(
            $"api/alerts/{id}/status",
            new { Status = AlertStatus },
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }

        if (!response.IsSuccessStatusCode)
        {
            try
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
                PageError = error?.Message ?? "The alert status could not be updated.";
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "The MDMS API returned an unreadable alert-status error.");
                PageError = "The alert status could not be updated.";
            }

            await OnGetAsync(severity, status, null, cancellationToken);
            return Page();
        }

        return RedirectToPage(new { severity, status, notice = "updated" });
    }

    private HttpClient CreateApiClient()
    {
        var accessToken = User.FindFirst("mdms:access_token")?.Value;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException("The authenticated session does not contain an API access token.");
        }

        var client = httpClientFactory.CreateClient("MdmsApi");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public sealed record AlertEntry(
        Guid Id,
        Guid? MeterId,
        string? MeterSerialNumber,
        string? CustomerName,
        string Title,
        string Severity,
        string Status,
        DateTimeOffset CreatedAtUtc);

    private sealed record ApiError(string? Message);
}
