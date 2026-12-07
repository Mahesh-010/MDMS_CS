using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Enterprise;

public sealed class SettingsModel(IHttpClientFactory httpClientFactory, ILogger<SettingsModel> logger) : PageModel
{
    [BindProperty] public SettingsInput Input { get; set; } = new();
    public string? PageError { get; private set; }
    public string? ToastMessage { get; private set; }
    public string? CurrentUserName => User.Identity?.Name;
    public string? CurrentUserEmail => User.FindFirstValue(ClaimTypes.Email);

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid) { await LoadPageErrorOnlyAsync(ct); return Page(); }
        using var client = CreateApiClient();
        using var response = await client.PutAsJsonAsync("api/settings/enterprise", Input, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return await RedirectToLoginAsync();
        if (!response.IsSuccessStatusCode)
        {
            var error = await ReadErrorAsync(response, ct);
            ModelState.AddModelError(string.Empty, response.StatusCode == HttpStatusCode.Conflict
                ? "These settings changed while you were editing. Reload the page and try again."
                : error ?? "Enterprise settings could not be saved.");
            await LoadPageErrorOnlyAsync(ct);
            return Page();
        }

        TempData["EnterpriseSettingsToast"] = "Enterprise settings saved.";
        return RedirectToPage();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        await LoadPageErrorOnlyAsync(ct);
        ToastMessage = TempData["EnterpriseSettingsToast"] as string;
    }

    private async Task LoadPageErrorOnlyAsync(CancellationToken ct)
    {
        try
        {
            using var client = CreateApiClient();
            var settings = await client.GetFromJsonAsync<SettingsInput>("api/settings/enterprise", ct);
            if (settings is null) throw new JsonException("No enterprise settings were returned.");
            if (Input.ConcurrencyStamp == Guid.Empty) Input = settings;
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "The enterprise settings API could not be reached.");
            PageError = "Enterprise settings are temporarily unavailable.";
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "The enterprise settings API returned invalid data.");
            PageError = "Enterprise settings are temporarily unavailable.";
        }
    }

    private HttpClient CreateApiClient()
    {
        var token = User.FindFirst("mdms:access_token")?.Value;
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("The authenticated session is missing its API token.");
        var client = httpClientFactory.CreateClient("MdmsApi");
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<IActionResult> RedirectToLoginAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToPage("/Auth/Login");
    }

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ApiProblem>(ct);
            var fieldErrors = problem?.Errors?.Values.SelectMany(messages => messages).FirstOrDefault();
            return fieldErrors ?? problem?.Message ?? problem?.Detail ?? problem?.Title;
        }
        catch (JsonException) { return null; }
    }

    public sealed class SettingsInput
    {
        [Range(30, 3650, ErrorMessage = "Data retention must be between 30 and 3650 days.")]
        public int DataRetentionDays { get; set; }
        [Range(5, 240, ErrorMessage = "Auto-logout must be between 5 and 240 minutes.")]
        public int AutoLogoutMinutes { get; set; }
        [Range(30, 3650, ErrorMessage = "Audit-log retention must be between 30 and 3650 days.")]
        public int AuditLogRetentionDays { get; set; }
        [Required, StringLength(64)] public string TimeZone { get; set; } = "Asia/Kolkata";
        [Required, StringLength(16)] public string DefaultLanguage { get; set; } = "en-IN";
        [Required, StringLength(3)] public string Currency { get; set; } = "INR";
        public bool EmailNotificationsEnabled { get; set; }
        public bool SmsNotificationsEnabled { get; set; }
        [Required] public Guid ConcurrencyStamp { get; set; }
    }

    private sealed record ApiProblem(string? Title, string? Detail, string? Message, Dictionary<string, string[]>? Errors);
}
