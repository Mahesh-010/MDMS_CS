using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class DashboardModel(
    IHttpClientFactory httpClientFactory,
    ILogger<DashboardModel> logger) : PageModel
{
    public string Range { get; private set; } = "week";
    public string ZoneName { get; private set; } = "Assigned zone";
    public string? PageError { get; private set; }
    public bool DataLoaded { get; private set; }
    public int MeterCount { get; private set; }
    public int ActiveMeterCount { get; private set; }
    public int PendingAlertCount { get; private set; }
    public int CriticalAlertCount { get; private set; }
    public IReadOnlyList<UsageTrendPoint> Usage { get; private set; } = [];
    public IReadOnlyList<AlertEntry> RecentAlerts { get; private set; } = [];

    public decimal CurrentUsage => Usage.Sum(item => item.CurrentKwh);
    public decimal PreviousUsage => Usage.Sum(item => item.PreviousKwh);
    public decimal ChartMaxKwh => Math.Max(
        1m,
        Usage.SelectMany(item => new[] { item.CurrentKwh, item.PreviousKwh }).DefaultIfEmpty().Max());

    public IReadOnlyList<decimal> ChartAxisLabels =>
    [
        ChartMaxKwh,
        ChartMaxKwh * 0.66m,
        ChartMaxKwh * 0.33m,
        0m
    ];

    public string CurrentPoints => BuildPoints(item => item.CurrentKwh);
    public string PreviousPoints => BuildPoints(item => item.PreviousKwh);
    public string PeriodLabel => Range switch
    {
        "day" => "Daily buckets",
        "week" => "Weekly buckets",
        "month" => "Monthly buckets",
        _ => "Yearly bucket"
    };

    public string ChangeDescription
    {
        get
        {
            if (PreviousUsage == 0)
            {
                return "No previous usage";
            }

            var change = (CurrentUsage - PreviousUsage) * 100m / PreviousUsage;
            return $"{(change >= 0 ? "+" : "")}{change.ToString("N1", CultureInfo.InvariantCulture)}% vs previous period";
        }
    }

    public async Task OnGetAsync(string? range, CancellationToken cancellationToken)
    {
        Range = range is "day" or "week" or "month" or "year" ? range : "week";

        var meters = await GetApiAsync<List<MeterEntry>>("api/meters", cancellationToken);
        var openAlerts = await GetApiAsync<MDMS.Web.Models.PagedResponse<AlertEntry>>("api/alerts?status=Open&pageSize=3", cancellationToken);
        var investigatingAlerts = await GetApiAsync<MDMS.Web.Models.PagedResponse<AlertEntry>>("api/alerts?status=Investigating&pageSize=3", cancellationToken);
        var criticalOpen = await GetApiAsync<MDMS.Web.Models.PagedResponse<AlertEntry>>("api/alerts?status=Open&severity=Critical&pageSize=1", cancellationToken);
        var criticalInvestigating = await GetApiAsync<MDMS.Web.Models.PagedResponse<AlertEntry>>("api/alerts?status=Investigating&severity=Critical&pageSize=1", cancellationToken);
        var usage = await GetApiAsync<List<UsageTrendPoint>>(
            $"api/reports/trend?period={Range}",
            cancellationToken);

        if (meters is null || openAlerts is null || investigatingAlerts is null || criticalOpen is null || criticalInvestigating is null || usage is null)
        {
            return;
        }

        MeterCount = meters.Count;
        ActiveMeterCount = meters.Count(meter => meter.Status == "Active");
        var zoneNames = meters.Select(meter => meter.ZoneName).Distinct(StringComparer.Ordinal).ToArray();
        ZoneName = zoneNames.Length switch
        {
            0 => "Assigned zone",
            1 => zoneNames[0],
            _ => "all service zones"
        };

        PendingAlertCount = openAlerts.TotalCount + investigatingAlerts.TotalCount;
        CriticalAlertCount = criticalOpen.TotalCount + criticalInvestigating.TotalCount;
        RecentAlerts = openAlerts.Items.Concat(investigatingAlerts.Items).OrderByDescending(alert => alert.CreatedAtUtc).Take(3).ToArray();
        Usage = usage;
        DataLoaded = true;
    }

    private async Task<T?> GetApiAsync<T>(string route, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var client = CreateApiClient();
            using var response = await client.GetAsync(route, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                PageError = "Your session has expired. Sign in again to continue.";
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The MDMS API returned {StatusCode} for {Route}.", response.StatusCode, route);
                PageError = "Dashboard data is temporarily unavailable.";
                return null;
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new JsonException($"The MDMS API returned an empty response for {route}.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not be reached for {Route}.", route);
            PageError = "Dashboard data is temporarily unavailable.";
            return null;
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid data for {Route}.", route);
            PageError = "Dashboard data is temporarily unavailable.";
            return null;
        }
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

    private string BuildPoints(Func<UsageTrendPoint, decimal> valueSelector)
    {
        if (Usage.Count == 0)
        {
            return "";
        }

        var max = (double)ChartMaxKwh;
        return string.Join(" ", Usage.Select((item, index) =>
        {
            var x = Usage.Count == 1 ? 260d : 15d + index * 490d / (Usage.Count - 1);
            var y = 130d - (double)valueSelector(item) / max * 110d;
            return $"{x.ToString("0.##", CultureInfo.InvariantCulture)},{y.ToString("0.##", CultureInfo.InvariantCulture)}";
        }));
    }

    public sealed record MeterEntry(string Status, string ZoneName);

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

    public sealed record UsageTrendPoint(
        string Period,
        DateOnly From,
        DateOnly To,
        decimal CurrentKwh,
        decimal PreviousKwh);
}
