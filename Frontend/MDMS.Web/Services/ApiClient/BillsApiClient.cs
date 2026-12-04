using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MDMS.Application.Common;

namespace MDMS.Web.Services.ApiClient;

public interface IBillsApiClient
{
    Task<PagedResult<BillRow>> GetBillsAsync(string? status, int page, int pageSize, CancellationToken cancellationToken);
}

public sealed class BillsApiClient(HttpClient httpClient) : IBillsApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PagedResult<BillRow>> GetBillsAsync(
        string? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        var route = $"api/bills?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(status)) route += "&status=" + Uri.EscapeDataString(status);
        using var response = await httpClient.GetAsync(route, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new ApiClientException(response.StatusCode, await ReadErrorAsync(response, cancellationToken));
        return await response.Content.ReadFromJsonAsync<PagedResult<BillRow>>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("The bills API returned an empty response.");
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ApiProblem>(JsonOptions, ct);
            return error?.Detail ?? error?.Title ?? $"The bills API returned {(int)response.StatusCode}.";
        }
        catch (JsonException)
        {
            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Your session has expired.",
                HttpStatusCode.Forbidden => "You do not have permission to view these bills.",
                _ => "The bills service is temporarily unavailable."
            };
        }
    }

    private sealed record ApiProblem(string? Title, string? Detail);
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
