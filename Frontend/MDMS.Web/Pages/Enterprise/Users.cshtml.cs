using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Enterprise;

public sealed class UsersModel(
    IHttpClientFactory httpClientFactory,
    ILogger<UsersModel> logger) : PageModel
{
    [BindProperty]
    public CreateUserInput Input { get; set; } = new();

    [BindProperty]
    public ResetZoneAdminPasswordInput PasswordReset { get; set; } = new();

    public IReadOnlyList<UserEntry> Users { get; private set; } = [];
    public IReadOnlyList<ZoneEntry> Zones { get; private set; } = [];
    public string? PageError { get; private set; }
    public string? CurrentUserEmail => User.FindFirstValue(ClaimTypes.Email);

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadDirectoryAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostCreateAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();
        TryValidateModel(Input, nameof(Input));

        if (Input.Role == "ZoneAdmin" && Input.ZoneId is null)
        {
            ModelState.AddModelError("Input.ZoneId", "Choose an active zone for a Zone Admin.");
        }

        if (!ModelState.IsValid)
        {
            await LoadDirectoryAsync(cancellationToken);
            return Page();
        }

        using var client = CreateApiClient();
        using var response = await client.PostAsJsonAsync("api/users", new
        {
            Input.FullName,
            Input.Email,
            Input.Password,
            Input.Role,
            Input.ZoneId
        }, cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }

        if (!response.IsSuccessStatusCode)
        {
            ApiError? apiError = null;
            try
            {
                apiError = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "The MDMS API returned an unreadable user-provisioning error.");
            }

            ModelState.AddModelError(string.Empty, apiError?.Message ?? "The account could not be created.");
            await LoadDirectoryAsync(cancellationToken);
            return Page();
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleStatusAsync(
        Guid id,
        bool isActive,
        CancellationToken cancellationToken)
    {
        using var client = CreateApiClient();
        using var response = await client.PatchAsJsonAsync(
            $"api/users/{id}/status",
            new { IsActive = isActive },
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }

        if (!response.IsSuccessStatusCode)
        {
            ApiError? apiError = null;
            try
            {
                apiError = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "The MDMS API returned an unreadable user-status error.");
            }

            PageError = apiError?.Message ?? "The account status could not be updated.";
            await LoadDirectoryAsync(cancellationToken);
            return Page();
        }

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostResetZoneAdminPasswordAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();
        TryValidateModel(PasswordReset, nameof(PasswordReset));

        if (PasswordReset.UserId == Guid.Empty)
        {
            ModelState.AddModelError("PasswordReset.UserId", "Choose a Zone Admin account.");
        }

        if (!ModelState.IsValid)
        {
            await LoadDirectoryAsync(cancellationToken);
            return Page();
        }

        using var client = CreateApiClient();
        using var response = await client.PatchAsJsonAsync(
            $"api/users/{PasswordReset.UserId}/password",
            new { PasswordReset.Password },
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }

        if (!response.IsSuccessStatusCode)
        {
            ApiError? apiError = null;
            try
            {
                apiError = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "The MDMS API returned an unreadable password-reset error.");
            }

            ModelState.AddModelError(string.Empty, apiError?.Message ?? "The password could not be reset.");
            await LoadDirectoryAsync(cancellationToken);
            return Page();
        }

        return RedirectToPage();
    }

    private async Task LoadDirectoryAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var client = CreateApiClient();
            var usersTask = client.GetFromJsonAsync<List<UserEntry>>("api/users", cancellationToken);
            var zonesTask = client.GetFromJsonAsync<List<ZoneEntry>>("api/zones", cancellationToken);
            await Task.WhenAll(usersTask, zonesTask);

            Users = await usersTask ?? throw new JsonException("The user directory response was empty.");
            Zones = (await zonesTask ?? throw new JsonException("The zone directory response was empty."))
                .Where(zone => zone.IsActive)
                .OrderBy(zone => zone.Name)
                .ToArray();
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not load the enterprise user directory.");
            PageError = "The user directory is temporarily unavailable.";
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid enterprise directory data.");
            PageError = "The user directory is temporarily unavailable.";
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

    public sealed class CreateUserInput
    {
        [Required, StringLength(160, MinimumLength = 2)]
        public string FullName { get; set; } = "";

        [Required, EmailAddress, StringLength(320)]
        public string Email { get; set; } = "";

        [Required, StringLength(128, MinimumLength = 12)]
        public string Password { get; set; } = "";

        [Required, RegularExpression("^(EndUser|ZoneAdmin)$")]
        public string Role { get; set; } = "EndUser";

        public Guid? ZoneId { get; set; }
    }

    public sealed class ResetZoneAdminPasswordInput
    {
        [Required]
        public Guid UserId { get; set; }

        [Required, StringLength(128, MinimumLength = 12)]
        public string Password { get; set; } = "";
    }

    public sealed record UserEntry(
        Guid Id,
        string FullName,
        string Email,
        string Role,
        bool IsActive,
        Guid? ZoneId);

    public sealed record ZoneEntry(
        Guid Id,
        string Code,
        string Name,
        string City,
        string State,
        bool IsActive,
        int MeterCount);

    private sealed record ApiError(string? Message);
}
