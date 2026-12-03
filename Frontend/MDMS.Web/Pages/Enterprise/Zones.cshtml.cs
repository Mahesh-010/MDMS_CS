namespace MDMS.Web.Pages.Enterprise;

public sealed class ZonesModel(
    IHttpClientFactory httpClientFactory,
    ILogger<ZonesModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    public IReadOnlyList<ZoneEntry> Zones { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Zones = await GetApiAsync<List<ZoneEntry>>("api/zones", cancellationToken) ?? [];
    }

    public sealed record ZoneEntry(
        Guid Id,
        string Code,
        string Name,
        string City,
        string State,
        bool IsActive,
        int MeterCount);
}
