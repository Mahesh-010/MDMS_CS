using System.Net.Http.Json;
using System.Text.Json;

namespace MDMS.Web.Services.ApiClient;

public interface IEndUserApiClient
{
    Task<IReadOnlyList<MyMeterRow>> GetMetersAsync(CancellationToken cancellationToken);
    Task<EndUserDashboard> GetDashboardAsync(CancellationToken cancellationToken);
    Task<ReadingSeries> GetReadingSeriesAsync(Guid meterId, string period, DateOnly anchor, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReadingRow>> GetReadingsAsync(Guid meterId, CancellationToken cancellationToken);
}

public sealed class EndUserApiClient(HttpClient httpClient) : IEndUserApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<MyMeterRow>> GetMetersAsync(CancellationToken ct) =>
        await GetAsync<List<MyMeterRow>>("api/me/meters", ct);

    public async Task<EndUserDashboard> GetDashboardAsync(CancellationToken ct) =>
        await GetAsync<EndUserDashboard>("api/dashboard/end-user", ct);

    public async Task<ReadingSeries> GetReadingSeriesAsync(Guid meterId, string period, DateOnly anchor, CancellationToken ct) =>
        await GetAsync<ReadingSeries>($"api/meters/{meterId:D}/readings/series?period={Uri.EscapeDataString(period)}&anchor={anchor:yyyy-MM-dd}", ct);

    public async Task<IReadOnlyList<ReadingRow>> GetReadingsAsync(Guid meterId, CancellationToken ct) =>
        await GetAsync<List<ReadingRow>>($"api/meters/{meterId:D}/readings", ct);

    private async Task<T> GetAsync<T>(string route, CancellationToken ct)
    {
        using var response = await httpClient.GetAsync(route, ct);
        await ApiResponseReader.EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct)
            ?? throw new InvalidDataException("The API returned an empty response.");
    }
}

public sealed record MyMeterRow(Guid Id, string SerialNumber, string Status, string ZoneName, DateTimeOffset? LastSyncedAtUtc, decimal? LatestConsumptionKwh);
public sealed record EndUserDashboard(string CustomerName, string ZoneName, string? MeterSerialNumber, DateTimeOffset? LastSyncedAtUtc, decimal CurrentMonthKwh, Guid? LatestBillId, decimal? LatestBillAmountInr, DateOnly? LatestBillDueDate, decimal OutstandingBalanceInr, decimal? LastPaymentAmountInr, DateOnly? LastPaymentPaidOn);
public sealed record ReadingSeries(string Period, DateOnly Anchor, IReadOnlyList<string> Labels, IReadOnlyList<decimal> Current, IReadOnlyList<decimal> Previous);
public sealed record ReadingRow(Guid Id, Guid MeterId, DateTimeOffset ReadAtUtc, decimal ReadingValue, decimal ConsumptionKwh, string Notes);
