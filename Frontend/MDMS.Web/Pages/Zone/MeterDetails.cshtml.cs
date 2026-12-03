using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class MeterDetailsModel(
    IHttpClientFactory httpClientFactory,
    ILogger<MeterDetailsModel> logger) : PageModel
{
    public MeterDetailsEntry? Meter { get; private set; }
    public IReadOnlyList<UsagePoint> Readings { get; private set; } = [];
    public IReadOnlyList<ReadingEntry> RecentReadings { get; private set; } = [];
    public IReadOnlyList<decimal> ChartAxisLabels =>
    [
        ChartMaxKwh,
        ChartMaxKwh * 0.66m,
        ChartMaxKwh * 0.33m,
        0m
    ];
    public decimal ChartMaxKwh => Math.Max(
        1m,
        Readings.SelectMany(item => new[] { item.CurrentKwh, item.PreviousKwh }).DefaultIfEmpty().Max());
    public decimal Last30DayUsage { get; private set; }
    public bool IsDatabaseRecord { get; private set; }
    public string? PageError { get; private set; }
    public string CurrentPoints => BuildPoints(item => item.CurrentKwh);
    public string PreviousPoints => BuildPoints(item => item.PreviousKwh);

    public async Task<IActionResult> OnGetAsync(string id, CancellationToken cancellationToken)
    {
        if (Guid.TryParse(id, out var meterId))
        {
            var meter = await GetApiAsync<MeterEntry>($"api/meters/{meterId:D}", cancellationToken);
            if (meter is null)
            {
                return PageError is null ? NotFound() : Page();
            }

            var readings = await GetApiAsync<List<MeterReadingEntry>>(
                $"api/meters/{meterId:D}/readings",
                cancellationToken);
            if (readings is null)
            {
                return Page();
            }

            IsDatabaseRecord = true;
            Meter = new MeterDetailsEntry(
                meter.SerialNumber,
                meter.OwnerName,
                meter.OwnerId.ToString(),
                meter.Address,
                meter.Status,
                meter.InstalledOn,
                meter.LatestConsumptionKwh ?? 0m,
                meter.LastReadAtUtc?.ToOffset(TimeSpan.FromMinutes(330)).DateTime,
                readings
                    .Where(reading => DateOnly.FromDateTime(reading.ReadAtUtc.UtcDateTime) >= DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-29))
                    .Sum(reading => reading.ConsumptionKwh),
                meter.ZoneName,
                "Not specified",
                "Latest consumption");
            Readings = BuildUsage(readings);
            RecentReadings = readings.Take(7)
                .Select(reading => new ReadingEntry(
                    DateOnly.FromDateTime(reading.ReadAtUtc.UtcDateTime),
                    reading.ConsumptionKwh))
                .ToArray();
            Last30DayUsage = Meter.MonthUsageKwh;
            return Page();
        }

        var previewMeter = ZoneDemoData.Meters.FirstOrDefault(
            meter => meter.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (previewMeter is null)
        {
            return NotFound();
        }

        Meter = new MeterDetailsEntry(
            previewMeter.Id,
            previewMeter.Owner,
            previewMeter.OwnerId,
            previewMeter.Address,
            previewMeter.Status,
            previewMeter.InstalledOn,
            previewMeter.LastReading,
            previewMeter.LastReadAt,
            previewMeter.MonthUsage,
            ZoneDemoData.ZoneName,
            previewMeter.Tariff,
            "Meter register");
        Readings = ZoneDemoData.UsageFor(previewMeter.Id)
            .Select((item, index) => new UsagePoint(
                DateOnly.FromDateTime(DateTime.Today.AddDays(index - 6)).ToString("dd MMM", CultureInfo.InvariantCulture),
                DateOnly.FromDateTime(DateTime.Today.AddDays(index - 6)),
                item.Current,
                item.Previous))
            .ToArray();
        RecentReadings = Readings.Reverse()
            .Select(item => new ReadingEntry(item.Date, item.CurrentKwh))
            .ToArray();
        Last30DayUsage = previewMeter.MonthUsage;
        return Page();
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
                PageError = response.StatusCode == HttpStatusCode.NotFound
                    ? "This meter is not available in your zone."
                    : "Meter details are temporarily unavailable.";
                return null;
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken)
                ?? throw new JsonException($"The MDMS API returned an empty response for {route}.");
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not be reached for {Route}.", route);
            PageError = "Meter details are temporarily unavailable.";
            return null;
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid data for {Route}.", route);
            PageError = "Meter details are temporarily unavailable.";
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

    private string BuildPoints(Func<UsagePoint, decimal> valueSelector)
    {
        if (Readings.Count == 0)
        {
            return "";
        }

        var max = (double)ChartMaxKwh;
        return string.Join(" ", Readings.Select((item, index) =>
        {
            var x = Readings.Count == 1 ? 260d : 15d + index * 490d / (Readings.Count - 1);
            var y = 130d - (double)valueSelector(item) / max * 110d;
            return $"{x.ToString("0.##", CultureInfo.InvariantCulture)},{y.ToString("0.##", CultureInfo.InvariantCulture)}";
        }));
    }

    private static IReadOnlyList<UsagePoint> BuildUsage(IReadOnlyList<MeterReadingEntry> readings)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var readingsByDate = readings
            .GroupBy(reading => DateOnly.FromDateTime(reading.ReadAtUtc.UtcDateTime))
            .ToDictionary(group => group.Key, group => group.Sum(reading => reading.ConsumptionKwh));

        return Enumerable.Range(0, 7)
            .Select(index =>
            {
                var date = today.AddDays(index - 6);
                return new UsagePoint(
                    date.ToString("dd MMM", CultureInfo.InvariantCulture),
                    date,
                    readingsByDate.GetValueOrDefault(date),
                    readingsByDate.GetValueOrDefault(date.AddDays(-7)));
            })
            .ToArray();
    }

    public sealed record MeterDetailsEntry(
        string SerialNumber,
        string OwnerName,
        string OwnerId,
        string Address,
        string Status,
        DateOnly InstalledOn,
        decimal LatestValue,
        DateTime? LastReadAt,
        decimal MonthUsageKwh,
        string ZoneName,
        string Tariff,
        string LatestValueLabel);

    public sealed record UsagePoint(string Period, DateOnly Date, decimal CurrentKwh, decimal PreviousKwh);

    public sealed record ReadingEntry(DateOnly Date, decimal ConsumptionKwh);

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

    public sealed record MeterReadingEntry(Guid Id, Guid MeterId, DateTimeOffset ReadAtUtc, decimal ConsumptionKwh);
}
