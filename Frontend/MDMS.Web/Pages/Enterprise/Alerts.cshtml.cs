using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using MDMS.Web.Models;

namespace MDMS.Web.Pages.Enterprise;

public sealed class AlertsModel(
    IHttpClientFactory httpClientFactory,
    ILogger<AlertsModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    public IReadOnlyList<AlertEntry> Alerts { get; private set; } = [];
    public IReadOnlyList<ZoneFilterEntry> Zones { get; private set; } = [];
    public string Search { get; private set; } = "";
    public string Severity { get; private set; } = "";
    public string Status { get; private set; } = "";
    public string Meter { get; private set; } = "";
    public Guid? ZoneId { get; private set; }
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; } = 1;
    public int TotalCount { get; private set; }
    private const int PageSize = 25;

    public async Task OnGetAsync([FromQuery(Name = "pageNumber")] int page = 1, string? search = null, string? severity = null, string? status = null, string? meter = null, Guid? zoneId = null, CancellationToken cancellationToken = default)
    {
        await LoadAlertsAsync(page, search, severity, status, meter, zoneId, cancellationToken);
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(
        Guid id,
        string newStatus,
        string? search,
        string? severity,
        string? status,
        string? meter,
        Guid? zoneId,
        int page,
        CancellationToken cancellationToken)
    {
        if (newStatus is not ("Investigating" or "Resolved"))
        {
            ModelState.AddModelError(string.Empty, "Choose Investigating or Resolved.");
            await LoadAlertsAsync(page, search, severity, status, meter, zoneId, cancellationToken);
            return Page();
        }

        try
        {
            using var client = CreateApiClient();
            using var response = await client.PatchAsJsonAsync(
                $"api/alerts/{id}/status",
                new { Status = newStatus },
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
            await LoadAlertsAsync(page, search, severity, status, meter, zoneId, cancellationToken);
            return Page();
        }

        return RedirectToPage(new { page, search, severity, status, meter, zoneId });
    }

    private async Task LoadAlertsAsync(int page, string? search, string? severity, string? status, string? meter, Guid? zoneId, CancellationToken cancellationToken)
    {
        Search = search?.Trim() ?? ""; Severity = severity ?? ""; Status = status ?? ""; Meter = meter?.Trim() ?? ""; ZoneId = zoneId;
        var route = $"api/alerts?page={Math.Max(1, page)}&pageSize={PageSize}&sortBy=createdAt&sortDirection=desc";
        if (Search.Length > 0) route += $"&search={Uri.EscapeDataString(Search)}";
        if (Severity.Length > 0) route += $"&severity={Uri.EscapeDataString(Severity)}";
        if (Status.Length > 0) route += $"&status={Uri.EscapeDataString(Status)}";
        if (Meter.Length > 0) route += $"&meter={Uri.EscapeDataString(Meter)}";
        if (ZoneId is Guid selectedZone) route += $"&zoneId={selectedZone:D}";
        var results = await GetApiAsync<PagedResponse<AlertEntry>>(route, cancellationToken);
        Alerts = results?.Items ?? []; CurrentPage = results?.Page ?? 1; TotalCount = results?.TotalCount ?? 0;
        TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
        Zones = await GetApiAsync<PagedResponse<ZoneFilterEntry>>("api/zones?pageSize=100", cancellationToken) is { } zones ? zones.Items : [];
    }

    public sealed record AlertEntry(
        Guid Id,
        Guid? MeterId,
        string? MeterSerialNumber,
        string? CustomerName,
        string Title,
        string Severity,
        string Status,
        DateTimeOffset CreatedAtUtc,
        Guid? ZoneId,
        string? ZoneName);
    public sealed record ZoneFilterEntry(Guid Id, string Name, string City, string State, bool IsActive, int MeterCount, double? Latitude, double? Longitude, string Pincode, string Description, Guid ConcurrencyStamp, Guid? AdminId, string? AdminName, int CustomerCount);
}
