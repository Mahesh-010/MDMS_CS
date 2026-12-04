using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MDMS.Web.Services.ApiClient;

namespace MDMS.Web.Pages;

public sealed class IndexModel(
    IHttpClientFactory httpClientFactory,
    ILogger<IndexModel> logger,
    IEndUserApiClient endUserApi,
    IBillsApiClient billsApi) : PageModel
{
    public int Months { get; private set; } = 12;
    public string FirstName => User.Identity?.Name?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "there";
    public IReadOnlyList<UsageMonth> Usage { get; private set; } = [];
    public string ChartPoints { get; private set; } = "";
    public decimal TotalUsage => Usage.Sum(item => item.ConsumptionKwh);
    public string? PageError { get; private set; }
    public EndUserDashboard? Dashboard { get; private set; }
    public IReadOnlyList<BillRow> RecentBills { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(int months = 12, CancellationToken cancellationToken = default)
    {
        Months = months is 6 or 12 ? months : 12;
        var accessToken = User.FindFirst("mdms:access_token")?.Value;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }

        try
        {
            Dashboard = await endUserApi.GetDashboardAsync(cancellationToken);
            RecentBills = (await billsApi.GetBillsAsync(null, null, "periodEnd", "desc", 1, cancellationToken)).Items.Take(3).ToArray();
            using var client = httpClientFactory.CreateClient("MdmsApi");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await client.GetAsync($"api/reports/usage?months={Months}", cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToPage("/Auth/Login");
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The MDMS API returned {StatusCode} for the end-user consumption chart.", response.StatusCode);
                PageError = "Your usage history is temporarily unavailable.";
                return Page();
            }

            Usage = await response.Content.ReadFromJsonAsync<List<UsageMonth>>(cancellationToken)
                ?? throw new JsonException("The usage history response was empty.");
            ChartPoints = BuildChartPoints(Usage);
            return Page();
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not load end-user usage history.");
            PageError = "Your usage history is temporarily unavailable.";
            return Page();
        }
        catch (ApiClientException exception) when (exception.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }
        catch (ApiClientException exception) when (exception.StatusCode == HttpStatusCode.Forbidden)
        {
            return RedirectToPage("/Errors/AccessDenied");
        }
        catch (ApiClientException exception)
        {
            logger.LogWarning(exception, "The end-user API could not load the dashboard.");
            PageError = "Your account summary is temporarily unavailable.";
            return Page();
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid end-user usage history.");
            PageError = "Your usage history is temporarily unavailable.";
            return Page();
        }
    }

    private static string BuildChartPoints(IReadOnlyList<UsageMonth> usage)
    {
        if (usage.Count == 0)
        {
            return "";
        }

        var maximum = Math.Max(1m, usage.Max(item => item.ConsumptionKwh));
        return string.Join(" ", usage.Select((item, index) =>
        {
            var x = usage.Count == 1 ? 279m : 24m + index * 510m / (usage.Count - 1);
            var y = 130m - item.ConsumptionKwh / maximum * 100m;
            return $"{x.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)},{y.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}";
        }));
    }

    public sealed record UsageMonth(DateOnly Month, decimal ConsumptionKwh);
}
