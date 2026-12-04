using System.Net.Http.Json;
using System.Text.Json;

namespace MDMS.Web.Services.ApiClient;

public interface IBillsApiClient
{
    Task<PagedResponse<BillRow>> GetBillsAsync(string? status, int page, int pageSize, CancellationToken cancellationToken);
}

public sealed class BillsApiClient(HttpClient httpClient) : IBillsApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PagedResponse<BillRow>> GetBillsAsync(
        string? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        var route = $"api/bills?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(status)) route += "&status=" + Uri.EscapeDataString(status);
        using var response = await httpClient.GetAsync(route, cancellationToken);
        await ApiResponseReader.EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<PagedResponse<BillRow>>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty bills response.");
    }
}

public sealed record BillRow(
    Guid Id,
    Guid MeterId,
    string MeterSerialNumber,
    string CustomerName,
    string ZoneName,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    DateOnly DueDate,
    decimal AmountInr,
    string Status)
{
    public string Number => $"INV-{Id.ToString("N")[..8].ToUpperInvariant()}";
    public string Period => $"{PeriodStart:dd MMM} – {PeriodEnd:dd MMM yyyy}";
    public DateOnly Issued => PeriodEnd;
    public DateOnly Due => DueDate;
    public decimal Amount => AmountInr;
}
