using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace MDMS.Web.Pages.Enterprise;

public sealed class MetersModel(
    IHttpClientFactory httpClientFactory,
    ILogger<MetersModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    [BindProperty]
    public string Status { get; set; } = "";

    public IReadOnlyList<MeterEntry> Meters { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Meters = await GetApiAsync<List<MeterEntry>>("api/meters", cancellationToken) ?? [];
    }

    public async Task<IActionResult> OnGetExportCsvAsync(CancellationToken cancellationToken)
    {
        using var client = CreateApiClient();
        using var response = await client.GetAsync("api/meters/export.csv", cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }
        if (!response.IsSuccessStatusCode)
        {
            PageError = "The meter export could not be generated.";
            await OnGetAsync(cancellationToken);
            return Page();
        }
        return File(await response.Content.ReadAsByteArrayAsync(cancellationToken), "text/csv; charset=utf-8", "meters.csv");
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        using var client = CreateApiClient();
        using var response = await client.PatchAsJsonAsync(
            $"api/meters/{id}/status",
            new { Status },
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
                PageError = error?.Message ?? "The meter status could not be updated.";
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "The MDMS API returned an unreadable meter-status error.");
                PageError = "The meter status could not be updated.";
            }

            await OnGetAsync(cancellationToken);
            return Page();
        }

        return RedirectToPage();
    }

    public sealed record MeterEntry(
        Guid Id,
        string SerialNumber,
        Guid OwnerId,
        string OwnerName,
        Guid ZoneId,
        string ZoneName,
        string Address,
        string Status,
        DateOnly InstalledOn,
        DateTimeOffset? LastReadAtUtc,
        decimal? LatestConsumptionKwh);

    private sealed record ApiError(string? Message);
}
