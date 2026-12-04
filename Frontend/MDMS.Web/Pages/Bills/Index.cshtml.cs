using System.Net;
using System.Text.Json;
using MDMS.Web.Services.ApiClient;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Bills;

public sealed class IndexModel(IBillsApiClient billsApi, ILogger<IndexModel> logger) : PageModel
{
    private const int PageSize = 5;

    public string Status { get; private set; } = "All";
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; }
    public int TotalCount { get; private set; }
    public IReadOnlyList<BillRow> Bills { get; private set; } = [];
    public string? PageError { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? status, int currentPage = 1, CancellationToken ct = default)
    {
        Status = status is "Paid" or "Due" or "Overdue" ? status : "All";
        try
        {
            var result = await billsApi.GetBillsAsync(Status == "All" ? null : Status, Math.Max(1, currentPage), PageSize, ct);
            Bills = result.Items;
            CurrentPage = result.Page;
            TotalCount = result.TotalCount;
            TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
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
        catch (Exception exception) when (exception is ApiClientException or HttpRequestException or InvalidDataException or JsonException)
        {
            logger.LogError(exception, "Could not load the signed-in customer's bills.");
            PageError = "Your bills are temporarily unavailable. Please try again.";
            return Page();
        }
    }
}
