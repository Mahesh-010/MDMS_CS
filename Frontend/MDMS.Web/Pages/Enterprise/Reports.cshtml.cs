using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace MDMS.Web.Pages.Enterprise;

public sealed class ReportsModel(
    IHttpClientFactory httpClientFactory,
    ILogger<ReportsModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    public ReportEntry? Summary { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Summary = await GetApiAsync<ReportEntry>("api/reports/summary", cancellationToken);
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
            await OnGetAsync(cancellationToken);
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
}
