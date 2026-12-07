using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MDMS.Web.Models;

namespace MDMS.Web.Pages.Zone;

public sealed class SettingsModel(
    IHttpClientFactory httpClientFactory,
    ILogger<SettingsModel> logger) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? ZoneId { get; set; }

    [BindProperty, Range(1, 100000)]
    public int HighConsumptionKwh { get; set; }

    [BindProperty, Range(0, 100000)]
    public int LowConsumptionKwh { get; set; }

    [BindProperty, Range(1, 168)]
    public int ReadingFrequencyHours { get; set; }

    [BindProperty, Range(1, 365)]
    public int InactiveMeterDays { get; set; }

    [BindProperty]
    public bool EmailNotifications { get; set; }

    [BindProperty]
    public bool SmsNotifications { get; set; }

    public string ZoneName { get; private set; } = "assigned zone";
    public string? PageError { get; private set; }
    public string? SuccessNotice { get; private set; }
    public IReadOnlyList<ZoneEntry> Zones { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        SuccessNotice = Request.Query["notice"] == "saved" ? "Zone settings saved." : null;
        await LoadZonesAsync(cancellationToken);

        if (User.IsInRole("EnterpriseAdmin") && ZoneId is null)
        {
            ZoneId = Zones.FirstOrDefault()?.Id;
        }

        await LoadSettingsAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostSaveAsync(CancellationToken cancellationToken)
    {
        if (HighConsumptionKwh <= LowConsumptionKwh)
        {
            ModelState.AddModelError(nameof(HighConsumptionKwh), "The high threshold must be greater than the low threshold.");
        }

        if (!ModelState.IsValid)
        {
            await LoadZonesAsync(cancellationToken);
            return Page();
        }

        using var client = CreateApiClient();
        using var response = await client.PutAsJsonAsync("api/zone-settings", new
        {
            ZoneId,
            HighConsumptionKwh,
            LowConsumptionKwh,
            ReadingFrequencyHours,
            InactiveMeterDays,
            EmailNotifications,
            SmsNotifications
        }, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }

        if (!response.IsSuccessStatusCode)
        {
            try
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
                PageError = error?.Message ?? "The zone settings could not be saved.";
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "The MDMS API returned an unreadable zone-settings error.");
                PageError = "The zone settings could not be saved.";
            }

            await LoadZonesAsync(cancellationToken);
            return Page();
        }

        return RedirectToPage(new { zoneId = ZoneId, notice = "saved" });
    }

    private async Task LoadZonesAsync(CancellationToken cancellationToken)
    {
        if (!User.IsInRole("EnterpriseAdmin"))
        {
            return;
        }

        try
        {
            using var client = CreateApiClient();
            Zones = (await client.GetFromJsonAsync<PagedResponse<ZoneEntry>>("api/zones?pageSize=100", cancellationToken)
                    ?? throw new JsonException("The zone response was empty."))
                .Items
                .Where(zone => zone.IsActive)
                .OrderBy(zone => zone.Name)
                .ToArray();
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not load zones for settings.");
            PageError = "Zone settings are temporarily unavailable.";
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid zones for settings.");
            PageError = "Zone settings are temporarily unavailable.";
        }
    }

    private async Task LoadSettingsAsync(CancellationToken cancellationToken)
    {
        if (PageError is not null || (User.IsInRole("EnterpriseAdmin") && ZoneId is null))
        {
            return;
        }

        try
        {
            using var client = CreateApiClient();
            var route = User.IsInRole("EnterpriseAdmin")
                ? $"api/zone-settings?zoneId={ZoneId}"
                : "api/zone-settings";
            var settings = await client.GetFromJsonAsync<SettingsEntry>(route, cancellationToken)
                ?? throw new JsonException("The settings response was empty.");
            ZoneId = settings.ZoneId;
            ZoneName = settings.ZoneName;
            HighConsumptionKwh = settings.HighConsumptionKwh;
            LowConsumptionKwh = settings.LowConsumptionKwh;
            ReadingFrequencyHours = settings.ReadingFrequencyHours;
            InactiveMeterDays = settings.InactiveMeterDays;
            EmailNotifications = settings.EmailNotifications;
            SmsNotifications = settings.SmsNotifications;
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not load zone settings.");
            PageError = "Zone settings are temporarily unavailable.";
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid zone settings.");
            PageError = "Zone settings are temporarily unavailable.";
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

    public sealed record ZoneEntry(Guid Id, string Code, string Name, string City, string State, bool IsActive, int MeterCount);
    private sealed record SettingsEntry(
        Guid ZoneId,
        string ZoneName,
        int HighConsumptionKwh,
        int LowConsumptionKwh,
        int ReadingFrequencyHours,
        int InactiveMeterDays,
        bool EmailNotifications,
        bool SmsNotifications);
    private sealed record ApiError(string? Message);
}
