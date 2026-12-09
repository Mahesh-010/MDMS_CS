using System.Net.Http.Json;
using System.Text.Json;

namespace MDMS.Web.Services.ApiClient;

public interface IBillsApiClient
{
    Task<PagedResponse<BillRow>> GetBillsAsync(string? status, string? search, string sortBy, string sortDirection, int page, CancellationToken cancellationToken);
    Task<BillDetailRow> GetBillDetailsAsync(Guid id, CancellationToken cancellationToken);
    Task<ApiFileDownload> GetBillPdfAsync(Guid id, CancellationToken cancellationToken);
    Task<PaymentRow> PayMockAsync(Guid id, string method, CancellationToken cancellationToken);
    Task<IReadOnlyList<PaymentRow>> GetPaymentsAsync(Guid id, CancellationToken cancellationToken);
}

public sealed class BillsApiClient(HttpClient httpClient) : IBillsApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<PagedResponse<BillRow>> GetBillsAsync(
        string? status, string? search, string sortBy, string sortDirection, int page, CancellationToken cancellationToken)
    {
        const int pageSize = 10;
        var route = $"api/bills?page={page}&pageSize={pageSize}&sortBy={Uri.EscapeDataString(sortBy)}&sortDirection={Uri.EscapeDataString(sortDirection)}";
        if (!string.IsNullOrWhiteSpace(status)) route += "&status=" + Uri.EscapeDataString(status);
        if (!string.IsNullOrWhiteSpace(search)) route += "&search=" + Uri.EscapeDataString(search);
        using var response = await httpClient.GetAsync(route, cancellationToken);
        await ApiResponseReader.EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<PagedResponse<BillRow>>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty bills response.");
    }

    public async Task<BillDetailRow> GetBillDetailsAsync(Guid id, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/bills/{id:D}/details", cancellationToken);
        await ApiResponseReader.EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BillDetailRow>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty bill detail response.");
    }

    public async Task<ApiFileDownload> GetBillPdfAsync(Guid id, CancellationToken cancellationToken)
    {
        var response = await httpClient.GetAsync(
            $"api/bills/{id:D}/pdf", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        try
        {
            await ApiResponseReader.EnsureSuccessAsync(response, cancellationToken);
            var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/pdf";
            return new ApiFileDownload(new ResponseOwnedStream(stream, response), contentType, $"bill-{id}.pdf");
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public async Task<PaymentRow> PayMockAsync(Guid id, string method, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync($"api/bills/{id:D}/payments/mock", new { method }, cancellationToken);
        await ApiResponseReader.EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<PaymentRow>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty payment response.");
    }

    public async Task<IReadOnlyList<PaymentRow>> GetPaymentsAsync(Guid id, CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync($"api/bills/{id:D}/payments", cancellationToken);
        await ApiResponseReader.EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<IReadOnlyList<PaymentRow>>(JsonOptions, cancellationToken) ?? [];
    }
}

public sealed record ApiFileDownload(Stream Content, string ContentType, string FileName);

internal sealed class ResponseOwnedStream(Stream inner, HttpResponseMessage response) : Stream
{
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
            response.Dispose();
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync();
        response.Dispose();
        GC.SuppressFinalize(this);
    }

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }
    public override void Flush() => inner.Flush();
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void SetLength(long value) => inner.SetLength(value);
    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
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
    DateOnly? PaidOn,
    decimal AmountInr,
    string Status)
{
    public string Number => $"INV-{Id.ToString("N")[..8].ToUpperInvariant()}";
    public string Period => $"{PeriodStart:dd MMM} – {PeriodEnd:dd MMM yyyy}";
    public DateOnly Issued => PeriodEnd;
    public DateOnly Due => DueDate;
    public decimal Amount => AmountInr;
}

public sealed record BillDetailRow(BillRow Bill, decimal TotalKwh, IReadOnlyList<BillDayRow> Days);
public sealed record BillDayRow(DateOnly Date, decimal Reading, decimal ConsumptionKwh, decimal CostInr);
public sealed record PaymentRow(Guid Id, string ReferenceNumber, decimal AmountInr, string Method, string Status, DateTimeOffset CreatedAtUtc, string BillStatus);
