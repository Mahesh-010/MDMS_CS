using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Profile;

public sealed class IndexModel(IHttpClientFactory clients, ILogger<IndexModel> logger) : PageModel
{
    [BindProperty] public ProfileInput Input { get; set; } = new();
    public string? PageError { get; private set; }
    public string? SuccessNotice { get; private set; }

    public async Task OnGetAsync(string? notice, CancellationToken ct)
    {
        SuccessNotice = notice == "saved" ? "Your profile and notification preferences were saved." : null;
        try
        {
            using var client = ApiClient();
            var profile = await client.GetFromJsonAsync<ProfileResponse>("api/settings/profile", ct);
            if (profile is not null) Input = new ProfileInput { FullName = profile.FullName, Email = profile.Email, Phone = profile.Phone, EmailNotifications = profile.EmailNotifications, SmsNotifications = profile.SmsNotifications };
        }
        catch (HttpRequestException ex) { logger.LogError(ex, "Could not load account settings."); PageError = "Account settings are temporarily unavailable."; }
    }

    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid) { await LoadProfile(ct); return Page(); }
        using var client = ApiClient();
        using var response = await client.PutAsJsonAsync("api/settings/profile", new { Input.FullName, Input.Phone, Input.EmailNotifications, Input.SmsNotifications }, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) { await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); return RedirectToPage("/Auth/Login"); }
        if (!response.IsSuccessStatusCode) { PageError = "Your settings could not be saved."; await LoadProfile(ct); return Page(); }
        return RedirectToPage(new { notice = "saved" });
    }

    private async Task LoadProfile(CancellationToken ct)
    {
        try { using var client = ApiClient(); var profile = await client.GetFromJsonAsync<ProfileResponse>("api/settings/profile", ct); if (profile is not null) { Input.Email = profile.Email; Input.FullName = Input.FullName.Length == 0 ? profile.FullName : Input.FullName; Input.Phone = profile.Phone; Input.EmailNotifications = profile.EmailNotifications; Input.SmsNotifications = profile.SmsNotifications; } }
        catch (HttpRequestException ex) { logger.LogWarning(ex, "Profile reload failed after save validation."); }
    }
    private HttpClient ApiClient() { var client = clients.CreateClient("MdmsApi"); client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", User.FindFirst("mdms:access_token")?.Value); return client; }
    private sealed record ProfileResponse(string FullName, string Email, string? Phone, bool EmailNotifications, bool SmsNotifications);
    public sealed class ProfileInput
    {
        [Required, StringLength(160, MinimumLength = 2)] public string FullName { get; set; } = "";
        [EmailAddress] public string Email { get; set; } = "";
        [Phone, StringLength(32)] public string? Phone { get; set; }
        public bool EmailNotifications { get; set; } = true;
        public bool SmsNotifications { get; set; }
    }
}
