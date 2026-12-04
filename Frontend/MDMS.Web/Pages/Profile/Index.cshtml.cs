using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Profile;

public sealed class IndexModel(IHttpClientFactory clients, ILogger<IndexModel> logger) : PageModel
{
    [BindProperty] public ProfileInput Input { get; set; } = new();
    [BindProperty] public ChangePasswordInput Password { get; set; } = new();
    [BindProperty] public string ActiveTab { get; set; } = "profile";
    public string? PageError { get; private set; }
    public string? SuccessNotice { get; private set; }

    public async Task<IActionResult> OnGetAsync(string? notice, string? tab, CancellationToken ct)
    {
        ActiveTab = ValidTab(tab);
        SuccessNotice = notice switch
        {
            "saved" => "Your profile and notification preferences were saved.",
            "password" => "Your password was changed successfully.",
            _ => null
        };
        await LoadProfile(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        ActiveTab = ValidTab(ActiveTab);
        if (!ModelState.IsValid) { await LoadProfile(ct); return Page(); }
        try
        {
            using var client = ApiClient();
            using var response = await client.PutAsJsonAsync("api/settings/profile", new
            {
                Input.FullName,
                Input.Phone,
                Input.EmailNotifications,
                Input.SmsNotifications
            }, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized) return await SignInAgain();
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Profile settings endpoint returned status {StatusCode}.", response.StatusCode);
                PageError = "Your settings could not be saved.";
                await LoadProfile(ct);
                return Page();
            }
            return RedirectToPage(new { notice = "saved", tab = ActiveTab });
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Could not save account settings.");
            PageError = "Your settings are temporarily unavailable.";
            await LoadProfile(ct);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostChangePasswordAsync(CancellationToken ct)
    {
        ActiveTab = "security";
        if (!ModelState.IsValid)
        {
            await LoadProfile(ct);
            return Page();
        }

        try
        {
            using var client = ApiClient();
            using var response = await client.PutAsJsonAsync("api/settings/password", new
            {
                Password.CurrentPassword,
                Password.NewPassword,
                Password.ConfirmPassword
            }, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized) return await SignInAgain();
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                await AddPasswordApiErrorsAsync(response, ct);
                await LoadProfile(ct);
                return Page();
            }
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Password change endpoint returned status {StatusCode}.", response.StatusCode);
                PageError = "Your password could not be changed. Please try again.";
                await LoadProfile(ct);
                return Page();
            }

            Password = new ChangePasswordInput();
            return RedirectToPage(new { notice = "password", tab = "security" });
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Could not complete a password change request.");
            PageError = "Password changes are temporarily unavailable.";
            await LoadProfile(ct);
            return Page();
        }
    }

    private async Task AddPasswordApiErrorsAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<PasswordApiProblem>(cancellationToken: ct);
            if (problem?.Errors is not null)
            {
                foreach (var (field, messages) in problem.Errors)
                {
                    var property = field.ToLowerInvariant() switch
                    {
                        "currentpassword" => nameof(Password.CurrentPassword),
                        "newpassword" => nameof(Password.NewPassword),
                        "confirmpassword" => nameof(Password.ConfirmPassword),
                        _ => string.Empty
                    };
                    foreach (var message in messages) ModelState.AddModelError($"Password.{property}", message);
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            logger.LogWarning("Password change endpoint returned a bad request without readable field errors.");
        }
        if (!ModelState.Any(pair => pair.Key.StartsWith("Password.", StringComparison.Ordinal)))
            PageError = "Check the password fields and try again.";
    }

    private async Task LoadProfile(CancellationToken ct)
    {
        try
        {
            using var client = ApiClient();
            using var response = await client.GetAsync("api/settings/profile", ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }
            if (!response.IsSuccessStatusCode) return;
            var profile = await response.Content.ReadFromJsonAsync<ProfileResponse>(cancellationToken: ct);
            if (profile is not null)
            {
                Input.Email = profile.Email;
                if (string.IsNullOrEmpty(Input.FullName)) Input.FullName = profile.FullName;
                Input.Phone = profile.Phone;
                Input.EmailNotifications = profile.EmailNotifications;
                Input.SmsNotifications = profile.SmsNotifications;
            }
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Profile reload failed while rendering account settings.");
            PageError ??= "Account settings are temporarily unavailable.";
        }
    }

    private HttpClient ApiClient()
    {
        var client = clients.CreateClient("MdmsApi");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", User.FindFirst("mdms:access_token")?.Value);
        return client;
    }

    private async Task<IActionResult> SignInAgain()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToPage("/Auth/Login");
    }

    private static string ValidTab(string? tab) => tab is "profile" or "security" or "notifications" ? tab : "profile";

    private sealed record ProfileResponse(string FullName, string Email, string? Phone, bool EmailNotifications, bool SmsNotifications);
    private sealed record PasswordApiProblem(Dictionary<string, string[]>? Errors);

    public sealed class ProfileInput
    {
        [Required, StringLength(160, MinimumLength = 2)] public string FullName { get; set; } = "";
        [EmailAddress] public string Email { get; set; } = "";
        [Phone, StringLength(32)] public string? Phone { get; set; }
        public bool EmailNotifications { get; set; } = true;
        public bool SmsNotifications { get; set; }
    }

    public sealed class ChangePasswordInput
    {
        [Required, DataType(DataType.Password)] public string CurrentPassword { get; set; } = "";
        [Required, DataType(DataType.Password), MinLength(12)] public string NewPassword { get; set; } = "";
        [Required, DataType(DataType.Password), Compare(nameof(NewPassword), ErrorMessage = "The confirmation password does not match.")] public string ConfirmPassword { get; set; } = "";
    }
}
