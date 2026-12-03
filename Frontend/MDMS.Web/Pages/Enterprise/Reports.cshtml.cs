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
