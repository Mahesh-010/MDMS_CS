using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class ReportsModel(
    IHttpClientFactory httpClientFactory,
    ILogger<ReportsModel> logger) : PageModel
{
    public Guid? MeterId { get; private set; }
    public string Period { get; private set; } = "month";
    public DateOnly From { get; private set; }
    public DateOnly To { get; private set; }
    public string ZoneName { get; private set; } = "Assigned zone";
    public string? PageError { get; private set; }
    public IReadOnlyList<MeterEntry> Meters { get; private set; } = [];
    public IReadOnlyList<UsageTrendPoint> Series { get; private set; } = [];
    public MeterEntry? SelectedMeter => Meters.FirstOrDefault(meter => meter.Id == MeterId);
    public int Days => To.DayNumber - From.DayNumber + 1;
    public int MetersIncluded => MeterId.HasValue ? 1 : Meters.Count;

    public decimal ChartMaxKwh => Math.Max(
        1m,
        Series.SelectMany(point => new[] { point.CurrentKwh, point.PreviousKwh }).DefaultIfEmpty().Max());

    public IReadOnlyList<decimal> ChartAxisLabels =>
    [
        ChartMaxKwh,
        ChartMaxKwh * 0.66m,
        ChartMaxKwh * 0.33m,
        0m
    ];

    public string CurrentPoints => BuildPoints(point => point.CurrentKwh);
    public string PreviousPoints => BuildPoints(point => point.PreviousKwh);

    public async Task OnGetAsync(
        Guid? meterId,
        string? period,
        DateOnly? from,
        DateOnly? to,
        CancellationToken cancellationToken)
    {
        Period = period is "day" or "week" or "month" or "year" ? period : "month";
        To = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        From = from ?? To.AddDays(1 - (Period == "year" ? 365 : 30));
        MeterId = meterId;

        if (From > To || To > DateOnly.FromDateTime(DateTime.UtcNow) || To.DayNumber - From.DayNumber > 364)
        {
            PageError = "Choose a date range no later than today and no longer than 365 days.";
            return;
        }

        var meters = await GetApiAsync<List<MeterEntry>>("api/meters", cancellationToken);
        if (meters is null)
        {
            return;
        }

        Meters = meters;
        var zoneNames = Meters.Select(meter => meter.ZoneName).Distinct(StringComparer.Ordinal).ToArray();
        ZoneName = zoneNames.Length switch
        {
            0 => "Assigned zone",
            1 => zoneNames[0],
            _ => "all service zones"
        };

        if (MeterId is Guid selectedMeterId && !Meters.Any(meter => meter.Id == selectedMeterId))
        {
            PageError = "The selected meter is not available in your zone.";
            MeterId = null;
            return;
        }

        var route = $"api/reports/trend?period={Period}&from={From:yyyy-MM-dd}&to={To:yyyy-MM-dd}";
        if (MeterId is Guid id)
        {
            route += $"&meterId={id:D}";
        }

        Series = await GetApiAsync<List<UsageTrendPoint>>(route, cancellationToken) ?? [];
    }

    public Task<IActionResult> OnGetConsumptionCsvAsync(string? period, Guid? meterId, DateOnly? from, DateOnly? to, CancellationToken ct) =>
        DownloadConsumptionAsync("csv", period, meterId, from, to, ct);

    public Task<IActionResult> OnGetConsumptionPdfAsync(string? period, Guid? meterId, DateOnly? from, DateOnly? to, CancellationToken ct) =>
        DownloadConsumptionAsync("pdf", period, meterId, from, to, ct);

    private async Task<IActionResult> DownloadConsumptionAsync(string format, string? period, Guid? meterId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var endDate = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var startDate = from ?? endDate.AddDays(1 - (period == "year" ? 365 : 30));
        if (startDate > endDate || endDate > DateOnly.FromDateTime(DateTime.UtcNow) || endDate.DayNumber - startDate.DayNumber > 364)
            return BadRequest("Choose a date range no later than today and no longer than 365 days.");
        using var client = CreateApiClient();
        var route = $"api/reports/consumption.{format}?from={startDate:yyyy-MM-dd}&to={endDate:yyyy-MM-dd}";
        if (meterId is Guid selectedMeter) route += $"&meterId={selectedMeter:D}";
        using var response = await client.GetAsync(route, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }
        if (!response.IsSuccessStatusCode)
        {
            PageError = "The consumption report could not be generated for the selected period.";
            await OnGetAsync(meterId, period, startDate, endDate, ct);
            return Page();
        }
        var mediaType = response.Content.Headers.ContentType?.MediaType ?? (format == "pdf" ? "application/pdf" : "text/csv");
        return File(await response.Content.ReadAsByteArrayAsync(ct), mediaType, $"zone-consumption.{format}");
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
                PageError = "Usage reports are temporarily unavailable.";
                return null;
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new JsonException($"The MDMS API returned an empty response for {route}.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not be reached for {Route}.", route);
            PageError = "Usage reports are temporarily unavailable.";
            return null;
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid data for {Route}.", route);
            PageError = "Usage reports are temporarily unavailable.";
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
        if (Series.Count == 0)
        {
            return "";
        }

        var max = (double)ChartMaxKwh;
        return string.Join(" ", Series.Select((point, index) =>
        {
            var x = Series.Count == 1 ? 260d : 15d + index * 490d / (Series.Count - 1);
            var y = 130d - (double)valueSelector(point) / max * 110d;
            return $"{x.ToString("0.##", CultureInfo.InvariantCulture)},{y.ToString("0.##", CultureInfo.InvariantCulture)}";
        }));
    }

    public sealed record MeterEntry(
        Guid Id,
        string SerialNumber,
        Guid OwnerId,
        string OwnerName,
        Guid ZoneId,
        string ZoneName,
        string Address,
        string Status,
        DateOnly InstalledOn,
        DateTimeOffset? LastReadAtUtc,
        decimal? LatestConsumptionKwh);

    public sealed record UsageTrendPoint(
        string Period,
        DateOnly From,
        DateOnly To,
        decimal CurrentKwh,
        decimal PreviousKwh);
}
