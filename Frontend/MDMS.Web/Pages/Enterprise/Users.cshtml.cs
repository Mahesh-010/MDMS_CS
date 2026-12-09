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
using MDMS.Web.Models;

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
    public IReadOnlyList<UserEntry> ZoneAdmins { get; private set; } = [];
    public IReadOnlyList<ZoneEntry> Zones { get; private set; } = [];
    public string Search { get; private set; } = "";
    public string NameFilter { get; private set; } = "";
    public string EmailFilter { get; private set; } = "";
    public string RoleFilter { get; private set; } = "";
    public string StatusFilter { get; private set; } = "";
    public Guid? ZoneFilter { get; private set; }
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; } = 1;
    public int TotalCount { get; private set; }
    private const int PageSize = 25;
    public string? PageError { get; private set; }
    public string? CurrentUserEmail => User.FindFirstValue(ClaimTypes.Email);

    public async Task OnGetAsync([FromQuery(Name = "pageNumber")] int page = 1, string? search = null, string? name = null, string? email = null, string? role = null, string? status = null, Guid? zoneId = null, CancellationToken cancellationToken = default)
    {
        SetFilters(search, name, email, role, status, zoneId);
        await LoadDirectoryAsync(cancellationToken, page);
    }

    public async Task<IActionResult> OnPostCreateAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();
        TryValidateModel(Input, nameof(Input));

        if (Input.ZoneId is null)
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
        [FromQuery(Name = "pageNumber")] int page = 1,
        string? search = null,
        string? name = null,
        string? email = null,
        string? role = null,
        string? status = null,
        Guid? zoneId = null,
        CancellationToken cancellationToken = default)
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
            SetFilters(search, name, email, role, status, zoneId);
            await LoadDirectoryAsync(cancellationToken, page);
            return Page();
        }

        // `page` is reserved by Razor Pages for the target page path. Use the
        // query parameter name expected by the handler so the redirect does
        // not produce the invalid `/Enterprise/Users` validation error.
        return RedirectToPage(new { pageNumber = page, search, name, email, role, status, zoneId });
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

    private void SetFilters(string? search, string? name, string? email, string? role, string? status, Guid? zoneId)
    {
        Search = search?.Trim() ?? "";
        NameFilter = name?.Trim() ?? "";
        EmailFilter = email?.Trim() ?? "";
        RoleFilter = role ?? "";
        StatusFilter = status is "active" or "inactive" ? status : "";
        ZoneFilter = zoneId;
    }

    private async Task LoadDirectoryAsync(CancellationToken cancellationToken, int page = 1)
    {
        try
        {
            using var client = CreateApiClient();
            var userRoute = $"api/users?page={Math.Max(1, page)}&pageSize={PageSize}&sortBy=name&sortDirection=asc";
            if (Search.Length > 0) userRoute += $"&search={Uri.EscapeDataString(Search)}";
            if (NameFilter.Length > 0) userRoute += $"&name={Uri.EscapeDataString(NameFilter)}";
            if (EmailFilter.Length > 0) userRoute += $"&email={Uri.EscapeDataString(EmailFilter)}";
            if (RoleFilter.Length > 0) userRoute += $"&role={Uri.EscapeDataString(RoleFilter)}";
            if (StatusFilter.Length > 0) userRoute += $"&status={StatusFilter}";
            if (ZoneFilter is Guid selectedZone) userRoute += $"&zoneId={selectedZone:D}";
            var usersTask = client.GetFromJsonAsync<PagedResponse<UserEntry>>(userRoute, cancellationToken);
            var adminsTask = client.GetFromJsonAsync<PagedResponse<UserEntry>>("api/users?role=ZoneAdmin&pageSize=100&sortBy=name", cancellationToken);
            var zonesTask = client.GetFromJsonAsync<PagedResponse<ZoneEntry>>("api/zones?pageSize=100", cancellationToken);
            await Task.WhenAll(usersTask, adminsTask, zonesTask);

            var usersPage = await usersTask ?? throw new JsonException("The user directory response was empty.");
            Users = usersPage.Items;
            CurrentPage = usersPage.Page;
            TotalCount = usersPage.TotalCount;
            TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
            ZoneAdmins = (await adminsTask ?? throw new JsonException("The Zone Admin list response was empty.")).Items;
            Zones = (await zonesTask ?? throw new JsonException("The zone directory response was empty.")).Items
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
