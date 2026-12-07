namespace MDMS.Web.Pages.Enterprise;

public sealed class MapModel(IHttpClientFactory clients, ILogger<MapModel> logger) : EnterpriseApiPageModel(clients, logger)
{
    public IReadOnlyList<MapMarker> Markers { get; private set; } = [];
    public async Task OnGetAsync(CancellationToken ct) => Markers = await GetApiAsync<List<MapMarker>>("api/zones/map", ct) ?? [];
    public sealed record MapMarker(Guid Id, string Name, string City, double Latitude, double Longitude, int CustomerCount, decimal MonthlyConsumptionKwh, int CriticalAlertCount);
}
