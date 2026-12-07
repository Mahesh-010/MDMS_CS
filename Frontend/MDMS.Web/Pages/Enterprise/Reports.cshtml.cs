using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace MDMS.Web.Pages.Enterprise;

public sealed class ReportsModel(
    IHttpClientFactory httpClientFactory,
    ILogger<ReportsModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    public ReportEntry? Summary { get; private set; }
    public string Period { get; private set; } = "month";
    public int Year { get; private set; } = DateTime.UtcNow.Year;
    public ZoneComparisonResponse? Comparison { get; private set; }
    public UserStatusEntry? UserStatus { get; private set; }
    public string ComparisonChartJson => JsonSerializer.Serialize(new
    {
        labels = Comparison?.Labels ?? [],
        datasets = Comparison?.Series.Select((series, index) => new
        {
            label = series.Zone,
            data = series.Values,
            backgroundColor = new[] { "#6d5ce8", "#22a06b", "#f0a33a", "#3484d8", "#d65e7b", "#27a6a1", "#8c63c7", "#75808d" }[index % 8]
        })
    });
    public string UserStatusChartJson => JsonSerializer.Serialize(new
    {
        labels = new[] { "Active", "Deactivated" },
        values = new[] { UserStatus?.Active ?? 0, UserStatus?.Deactivated ?? 0 }
    });

    public async Task OnGetAsync(int? year = null, string? period = null, CancellationToken cancellationToken = default)
    {
        Year = year is >= 2000 && year <= DateTime.UtcNow.Year ? year.Value : DateTime.UtcNow.Year;
        Period = period is "day" or "week" or "month" or "year" ? period : "month";
        Summary = await GetApiAsync<ReportEntry>("api/reports/summary", cancellationToken);
        Comparison = await GetApiAsync<ZoneComparisonResponse>($"api/reports/zone-comparison?period={Period}", cancellationToken);
        UserStatus = await GetApiAsync<UserStatusEntry>($"api/reports/user-status?year={Year}", cancellationToken);
    }

    public async Task<IActionResult> OnGetConsumptionCsvAsync(CancellationToken cancellationToken) =>
        await DownloadReportAsync("csv", cancellationToken);

    public async Task<IActionResult> OnGetConsumptionPdfAsync(CancellationToken cancellationToken) =>
        await DownloadReportAsync("pdf", cancellationToken);

    private async Task<IActionResult> DownloadReportAsync(string format, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var from = today.AddDays(-29);
        using var client = CreateApiClient();
        using var response = await client.GetAsync(
            $"api/reports/consumption.{format}?from={from:yyyy-MM-dd}&to={today:yyyy-MM-dd}",
            cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }
        if (!response.IsSuccessStatusCode)
        {
            PageError = "The consumption report could not be generated.";
            await OnGetAsync(cancellationToken: cancellationToken);
            return Page();
        }
        var contentType = response.Content.Headers.ContentType?.MediaType ?? (format == "pdf" ? "application/pdf" : "text/csv");
        return File(await response.Content.ReadAsByteArrayAsync(cancellationToken), contentType, $"consumption-report.{format}");
    }

    public sealed record ReportEntry(
        int MeterCount,
        int ActiveMeterCount,
        int CustomerCount,
        int ReadingCount,
        decimal ConsumptionKwh,
        decimal UnpaidAmountInr,
        int OpenAlertCount,
        DateOnly From,
        DateOnly To);

    public sealed record ZoneComparisonResponse(IReadOnlyList<string> Labels, IReadOnlyList<ZoneComparisonSeries> Series);
    public sealed record ZoneComparisonSeries(string Zone, IReadOnlyList<decimal> Values);
    public sealed record UserStatusEntry(int Year, int Active, int Deactivated);
}
