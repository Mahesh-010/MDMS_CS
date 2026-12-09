using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace MDMS.Web.Pages.Enterprise;

public sealed class DashboardModel(
    IHttpClientFactory httpClientFactory,
    ILogger<DashboardModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    public int UserCount { get; private set; }
    public int ActiveUserCount { get; private set; }
    public int ZoneCount { get; private set; }
    public int ActiveZoneCount { get; private set; }
    public int MeterCount { get; private set; }
    public int ActiveMeterCount { get; private set; }
    public int OpenAlertCount { get; private set; }
    public int ReadingCount { get; private set; }
    public string Period { get; private set; } = "month";
    public IReadOnlyList<UsageTrendEntry> Usage { get; private set; } = [];
    public decimal TotalUsage => Usage.Sum(item => item.CurrentKwh);
    public string ChartPoints { get; private set; } = "";
    public IReadOnlyList<AverageZoneUsageEntry> AverageZoneUsage { get; private set; } = [];
    public IReadOnlyList<AlertEntry> CriticalAlerts { get; private set; } = [];
    public string AverageZoneChartJson => JsonSerializer.Serialize(new
    {
        labels = AverageZoneUsage.Select(item => item.Zone),
        values = AverageZoneUsage.Select(item => item.AverageKwh)
    });

    public async Task OnGetAsync(string? period = null, CancellationToken cancellationToken = default)
    {
        Period = period is "day" or "week" or "month" or "year" ? period : "month";
        var users = await GetApiAsync<MDMS.Web.Models.PagedResponse<UserEntry>>("api/users?pageSize=1", cancellationToken);
        var activeUsers = await GetApiAsync<MDMS.Web.Models.PagedResponse<UserEntry>>("api/users?status=active&pageSize=1", cancellationToken);
        var zones = await GetApiAsync<MDMS.Web.Models.PagedResponse<ZoneEntry>>("api/zones?pageSize=1", cancellationToken);
        var activeZones = await GetApiAsync<MDMS.Web.Models.PagedResponse<ZoneEntry>>("api/zones?status=active&pageSize=1", cancellationToken);
        var meters = await GetApiAsync<List<MeterEntry>>("api/meters", cancellationToken);
        var report = await GetApiAsync<ReportEntry>("api/reports/summary", cancellationToken);
        var openAlerts = await GetApiAsync<MDMS.Web.Models.PagedResponse<AlertEntry>>("api/alerts?status=Open&pageSize=1", cancellationToken);
        var investigatingAlerts = await GetApiAsync<MDMS.Web.Models.PagedResponse<AlertEntry>>("api/alerts?status=Investigating&pageSize=1", cancellationToken);
        Usage = await GetApiAsync<List<UsageTrendEntry>>($"api/reports/trend?period={Period}", cancellationToken) ?? [];
        var comparison = await GetApiAsync<ZoneComparisonResponse>("api/reports/zone-comparison?period=month", cancellationToken);
        var criticalOpen = await GetApiAsync<MDMS.Web.Models.PagedResponse<AlertEntry>>("api/alerts?severity=Critical&status=Open&pageSize=5&sortBy=createdAt&sortDirection=desc", cancellationToken);
        var criticalInvestigating = await GetApiAsync<MDMS.Web.Models.PagedResponse<AlertEntry>>("api/alerts?severity=Critical&status=Investigating&pageSize=5&sortBy=createdAt&sortDirection=desc", cancellationToken);

        UserCount = users?.TotalCount ?? 0;
        ActiveUserCount = activeUsers?.TotalCount ?? 0;
        ZoneCount = zones?.TotalCount ?? 0;
        ActiveZoneCount = activeZones?.TotalCount ?? 0;
        MeterCount = meters?.Count ?? 0;
        ActiveMeterCount = meters?.Count(meter => meter.Status == "Active") ?? 0;
        OpenAlertCount = (openAlerts?.TotalCount ?? 0) + (investigatingAlerts?.TotalCount ?? 0);
        ReadingCount = report?.ReadingCount ?? 0;
        ChartPoints = BuildChartPoints(Usage);
        if (comparison is not null)
            AverageZoneUsage = comparison.Series.Select(series => new AverageZoneUsageEntry(series.Zone,
                series.Values.Count == 0 ? 0m : series.Values.Average())).OrderByDescending(item => item.AverageKwh).ToArray();
        CriticalAlerts = (criticalOpen?.Items ?? []).Concat(criticalInvestigating?.Items ?? [])
            .OrderByDescending(alert => alert.CreatedAtUtc).Take(5).ToArray();
    }

    private static string BuildChartPoints(IReadOnlyList<UsageTrendEntry> usage)
    {
        if (usage.Count == 0)
        {
            return "";
        }

        var maximum = Math.Max(1m, usage.Max(item => item.CurrentKwh));
        return string.Join(" ", usage.Select((item, index) =>
        {
            var x = usage.Count == 1 ? 279m : 24m + index * 510m / (usage.Count - 1);
            var y = 130m - item.CurrentKwh / maximum * 100m;
            return $"{x.ToString("0.##", CultureInfo.InvariantCulture)},{y.ToString("0.##", CultureInfo.InvariantCulture)}";
        }));
    }

    public sealed record UserEntry(Guid Id, string FullName, string Email, string Role, bool IsActive, Guid? ZoneId);
    public sealed record ZoneEntry(Guid Id, string Code, string Name, string City, string State, bool IsActive, int MeterCount);
    public sealed record MeterEntry(Guid Id, string SerialNumber, string Status);
    public sealed record AlertEntry(Guid Id, Guid? MeterId, string? MeterSerialNumber, string? CustomerName,
        string Title, string Severity, string Status, DateTimeOffset CreatedAtUtc, Guid? ZoneId, string? ZoneName);
    public sealed record ReportEntry(int ReadingCount);
    public sealed record UsageTrendEntry(string Period, DateOnly From, DateOnly To, decimal CurrentKwh, decimal PreviousKwh);
    public sealed record ZoneComparisonResponse(IReadOnlyList<string> Labels, IReadOnlyList<ZoneComparisonSeries> Series);
    public sealed record ZoneComparisonSeries(string Zone, IReadOnlyList<decimal> Values);
    public sealed record AverageZoneUsageEntry(string Zone, decimal AverageKwh);
}
