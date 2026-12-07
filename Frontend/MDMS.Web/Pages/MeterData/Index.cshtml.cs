using System.Net;
using MDMS.Web.Services.ApiClient;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.MeterData;

public sealed class IndexModel(IEndUserApiClient api) : PageModel
{
    public IReadOnlyList<MyMeterRow> Meters { get; private set; } = [];
    public IReadOnlyList<ReadingRow> Readings { get; private set; } = [];
    public ReadingSeries? Series { get; private set; }
    public Guid? MeterId { get; private set; }
    public string Period { get; private set; } = "month";
    public DateOnly Anchor { get; private set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public string? PageError { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid? meterId, string? period, DateOnly? anchor, CancellationToken ct)
    {
        Period = period is "day" or "week" or "month" or "year" ? period : "month";
        Anchor = anchor ?? DateOnly.FromDateTime(DateTime.UtcNow);
        try
        {
            Meters = await api.GetMetersAsync(ct);
            MeterId = Meters.FirstOrDefault(meter => meter.Id == meterId)?.Id ?? Meters.FirstOrDefault()?.Id;
            if (MeterId is Guid selected)
            {
                Series = await api.GetReadingSeriesAsync(selected, Period, Anchor, ct);
                Readings = await api.GetReadingsAsync(selected, ct);
            }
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
        catch (Exception exception) when (exception is ApiClientException or HttpRequestException or InvalidDataException)
        {
            PageError = "Meter readings are temporarily unavailable.";
            return Page();
        }
    }
}
