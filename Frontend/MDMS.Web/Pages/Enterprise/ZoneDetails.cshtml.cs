namespace MDMS.Web.Pages.Enterprise;

public sealed class ZoneDetailsModel(IHttpClientFactory clients, ILogger<ZoneDetailsModel> logger) : EnterpriseApiPageModel(clients, logger)
{
    public ZoneSummary? Summary { get; private set; }
    public IReadOnlyList<MeterRow> Meters { get; private set; } = [];
    public IReadOnlyList<UserRow> Users { get; private set; } = [];
    public ZoneInfo? Zone { get; private set; }

    public async Task OnGetAsync(Guid id, CancellationToken ct)
    {
        using var client = CreateApiClient();
        try
        {
            var zoneTask = client.GetFromJsonAsync<ZoneInfo>($"api/zones/{id}", ct);
            var summaryTask = client.GetFromJsonAsync<ZoneSummary>($"api/zones/{id}/summary", ct);
            var metersTask = client.GetFromJsonAsync<List<MeterRow>>($"api/meters?zoneId={id}", ct);
            var usersTask = client.GetFromJsonAsync<MDMS.Web.Models.PagedResponse<UserRow>>($"api/users?zoneId={id}&pageSize=100", ct);
            await Task.WhenAll(zoneTask, summaryTask, metersTask, usersTask);
            Zone = await zoneTask;
            Summary = await summaryTask;
            Meters = await metersTask ?? [];
            Users = (await usersTask)?.Items ?? [];
            if (Zone is null) PageError = "The requested zone could not be found.";
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            logger.LogError(ex, "Unable to load details for zone {ZoneId}.", id);
            PageError = "Zone details are temporarily unavailable.";
        }
    }

    public sealed record ZoneInfo(Guid Id, string Code, string Name, string City, string State, bool IsActive, int MeterCount, double? Latitude, double? Longitude, string Pincode, string Description, Guid ConcurrencyStamp, Guid? AdminId, string? AdminName, int CustomerCount);
    public sealed record ZoneSummary(int MeterCount, int CustomerCount, int CriticalAlertCount, decimal MonthlyConsumptionKwh);
    public sealed record MeterRow(Guid Id, string SerialNumber, Guid OwnerId, string OwnerName, Guid ZoneId, string ZoneName, string Address, string Status, DateOnly InstalledOn, DateTimeOffset? LastReadAtUtc, decimal? LatestConsumptionKwh);
    public sealed record UserRow(Guid Id, string FullName, string Email, string Role, bool IsActive, Guid? ZoneId);
}
