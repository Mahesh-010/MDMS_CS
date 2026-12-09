using System.Net;
using System.Text.Json;
using MDMS.Web.Services.ApiClient;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Bills;

public sealed class DetailsModel(IBillsApiClient billsApi, ILogger<DetailsModel> logger) : PageModel
{
    public BillDetailRow? Details { get; private set; }
    public string? PageError { get; private set; }
    public string? PaymentMessage { get; private set; }
    public IReadOnlyList<PaymentRow> Payments { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(Guid id, string? paymentStatus = null, CancellationToken ct = default)
    {
        PaymentMessage = paymentStatus switch
        {
            "succeeded" => "Payment completed successfully.",
            "failed" => "Payment failed. The bill remains unpaid.",
            _ => null
        };
        try
        {
            Details = await billsApi.GetBillDetailsAsync(id, ct);
            Payments = await billsApi.GetPaymentsAsync(id, ct);
            return Page();
        }
        catch (ApiClientException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return NotFound();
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
            logger.LogError(exception, "Could not load bill details for {BillId}.", id);
            PageError = "Bill details are temporarily unavailable. Please try again.";
            return Page();
        }
    }

    public async Task<IActionResult> OnPostPayAsync(Guid id, string method, CancellationToken ct)
    {
        try
        {
            var result = await billsApi.PayMockAsync(id, method, ct);
            return RedirectToPage(new { id, paymentStatus = result.Status == "Succeeded" ? "succeeded" : "failed" });
        }
        catch (ApiClientException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return NotFound();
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
        catch (ApiClientException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            return RedirectToPage(new { id, paymentStatus = "failed" });
        }
    }

    public async Task<IActionResult> OnGetDownloadPdfAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var download = await billsApi.GetBillPdfAsync(id, ct);
            return File(download.Content, download.ContentType, download.FileName);
        }
        catch (ApiClientException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return NotFound();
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
        catch (Exception exception) when (exception is ApiClientException or HttpRequestException or InvalidDataException)
        {
            logger.LogError(exception, "Could not download the PDF for bill {BillId}.", id);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "The bill PDF is temporarily unavailable.");
        }
    }
}
