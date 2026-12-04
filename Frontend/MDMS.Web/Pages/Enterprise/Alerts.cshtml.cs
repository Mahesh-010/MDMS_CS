using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace MDMS.Web.Pages.Enterprise;

public sealed class AlertsModel(
    IHttpClientFactory httpClientFactory,
    ILogger<AlertsModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    public IReadOnlyList<AlertEntry> Alerts { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAlertsAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(
        Guid id,
        string status,
        CancellationToken cancellationToken)
    {
        if (status is not ("Investigating" or "Resolved"))
        {
            ModelState.AddModelError(string.Empty, "Choose Investigating or Resolved.");
            await LoadAlertsAsync(cancellationToken);
            return Page();
        }

        try
        {
            using var client = CreateApiClient();
            using var response = await client.PatchAsJsonAsync(
                $"api/alerts/{id}/status",
                new { Status = status },
                cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                PageError = "Your session has expired. Sign in again to continue.";
            }
            else if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The MDMS API returned {StatusCode} updating alert {AlertId}.", response.StatusCode, id);
                PageError = "The alert could not be updated. Refresh and try again.";
            }
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not update alert {AlertId}.", id);
            PageError = "The alert could not be updated. Please try again later.";
        }

        if (PageError is not null)
        {
            await LoadAlertsAsync(cancellationToken);
            return Page();
        }

        return RedirectToPage();
    }

    private async Task LoadAlertsAsync(CancellationToken cancellationToken)
    {
        Alerts = await GetApiAsync<List<AlertEntry>>("api/alerts", cancellationToken) ?? [];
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
}
