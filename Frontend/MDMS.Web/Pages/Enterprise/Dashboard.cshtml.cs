using System.Globalization;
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
    public int Months { get; private set; } = 12;
    public IReadOnlyList<UsageEntry> Usage { get; private set; } = [];
    public decimal TotalUsage => Usage.Sum(item => item.ConsumptionKwh);
    public string ChartPoints { get; private set; } = "";

    public async Task OnGetAsync(int months = 12, CancellationToken cancellationToken = default)
    {
        Months = months is 6 or 12 ? months : 12;
        var users = await GetApiAsync<List<UserEntry>>("api/users", cancellationToken);
        var zones = await GetApiAsync<List<ZoneEntry>>("api/zones", cancellationToken);
        var meters = await GetApiAsync<List<MeterEntry>>("api/meters", cancellationToken);
        var report = await GetApiAsync<ReportEntry>("api/reports/summary", cancellationToken);
        var alerts = await GetApiAsync<List<AlertEntry>>("api/alerts", cancellationToken);
        Usage = await GetApiAsync<List<UsageEntry>>($"api/reports/usage?months={Months}", cancellationToken) ?? [];

        UserCount = users?.Count ?? 0;
        ActiveUserCount = users?.Count(user => user.IsActive) ?? 0;
        ZoneCount = zones?.Count ?? 0;
        ActiveZoneCount = zones?.Count(zone => zone.IsActive) ?? 0;
        MeterCount = meters?.Count ?? 0;
        ActiveMeterCount = meters?.Count(meter => meter.Status == "Active") ?? 0;
        OpenAlertCount = alerts?.Count(alert => alert.Status != "Resolved") ?? 0;
        ReadingCount = report?.ReadingCount ?? 0;
        ChartPoints = BuildChartPoints(Usage);
    }

    private static string BuildChartPoints(IReadOnlyList<UsageEntry> usage)
    {
        if (usage.Count == 0)
        {
            return "";
        }

        var maximum = Math.Max(1m, usage.Max(item => item.ConsumptionKwh));
        return string.Join(" ", usage.Select((item, index) =>
        {
            var x = usage.Count == 1 ? 279m : 24m + index * 510m / (usage.Count - 1);
            var y = 130m - item.ConsumptionKwh / maximum * 100m;
            return $"{x.ToString("0.##", CultureInfo.InvariantCulture)},{y.ToString("0.##", CultureInfo.InvariantCulture)}";
        }));
    }

    public sealed record UserEntry(Guid Id, string FullName, string Email, string Role, bool IsActive, Guid? ZoneId);
    public sealed record ZoneEntry(Guid Id, string Code, string Name, string City, string State, bool IsActive, int MeterCount);
    public sealed record MeterEntry(Guid Id, string SerialNumber, string Status);
    public sealed record AlertEntry(Guid Id, string Status);
    public sealed record ReportEntry(int ReadingCount);
    public sealed record UsageEntry(DateOnly Month, decimal ConsumptionKwh);
}
