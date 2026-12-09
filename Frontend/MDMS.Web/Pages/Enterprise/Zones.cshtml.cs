using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using MDMS.Web.Models;

namespace MDMS.Web.Pages.Enterprise;

public sealed class ZonesModel(IHttpClientFactory clients, ILogger<ZonesModel> logger) : EnterpriseApiPageModel(clients, logger)
{
    [BindProperty] public ZoneInput Input { get; set; } = new();
    [BindProperty] public Guid ZoneId { get; set; }
    [BindProperty] public bool IsActive { get; set; }
    public IReadOnlyList<ZoneEntry> Zones { get; private set; } = [];
    public IReadOnlyList<UserEntry> Admins { get; private set; } = [];
    public string Search { get; private set; } = "";
    public string NameFilter { get; private set; } = "";
    public string LocationFilter { get; private set; } = "";
    public string StatusFilter { get; private set; } = "";
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; } = 1;
    public int TotalCount { get; private set; }
    public const int PageSize = 25;
    public string? ToastMessage { get; private set; }

    public async Task OnGetAsync([FromQuery(Name = "pageNumber")] int page = 1, string? search = null, string? name = null, string? location = null, string? status = null, CancellationToken ct = default)
    {
        Search = search?.Trim() ?? ""; NameFilter = name?.Trim() ?? ""; LocationFilter = location?.Trim() ?? "";
        StatusFilter = status is "active" or "inactive" ? status : "";
        await LoadAsync(ct, page);
    }

    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if (!ModelState.IsValid) { await LoadAsync(ct); ViewData["OpenZoneForm"] = true; return Page(); }
        using var client = CreateApiClient();
        using var response = Input.Id is Guid id
            ? await client.PutAsJsonAsync($"api/zones/{id}", Input, ct)
            : await client.PostAsJsonAsync("api/zones", Input, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return await SignInRedirectAsync();
        if (!response.IsSuccessStatusCode)
        {
            var message = await ReadMessageAsync(response, ct);
            if (response.StatusCode == HttpStatusCode.Conflict) ModelState.AddModelError(string.Empty, "Someone else changed this zone. Refresh the page and try again.");
            else ModelState.AddModelError(string.Empty, message ?? "The zone could not be saved.");
            await LoadAsync(ct);
            ViewData["OpenZoneForm"] = true;
            return Page();
        }
        TempData["ZoneToast"] = Input.Id is null ? "Zone created." : "Zone updated.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleStatusAsync([FromQuery(Name = "pageNumber")] int page, string? search, string? name, string? location, string? status, CancellationToken ct)
    {
        using var client = CreateApiClient();
        using var response = await client.PatchAsJsonAsync($"api/zones/{ZoneId}/status", new { IsActive }, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return await SignInRedirectAsync();
        if (!response.IsSuccessStatusCode) { PageError = await ReadMessageAsync(response, ct) ?? "Zone status could not be changed."; Search = search ?? ""; NameFilter = name ?? ""; LocationFilter = location ?? ""; StatusFilter = status ?? ""; await LoadAsync(ct, page); return Page(); }
        TempData["ZoneToast"] = IsActive ? "Zone activated." : "Zone deactivated.";
        return RedirectToPage(new { page, search, name, location, status });
    }

    private async Task LoadAsync(CancellationToken ct, int page = 1)
    {
        try
        {
            using var client = CreateApiClient();
            var zonesRoute = $"api/zones?page={Math.Max(1, page)}&pageSize={PageSize}&sortBy=name&sortDirection=asc";
            if (Search.Length > 0) zonesRoute += $"&search={Uri.EscapeDataString(Search)}";
            if (NameFilter.Length > 0) zonesRoute += $"&name={Uri.EscapeDataString(NameFilter)}";
            if (LocationFilter.Length > 0) zonesRoute += $"&location={Uri.EscapeDataString(LocationFilter)}";
            if (StatusFilter.Length > 0) zonesRoute += $"&status={StatusFilter}";
            var zonesTask = client.GetFromJsonAsync<PagedResponse<ZoneEntry>>(zonesRoute, ct);
            var adminsTask = client.GetFromJsonAsync<PagedResponse<UserEntry>>("api/users?unassignedZoneAdminsOnly=true&pageSize=100", ct);
            await Task.WhenAll(zonesTask, adminsTask);
            var zonePage = await zonesTask ?? throw new JsonException("The zone list response was empty.");
            Zones = zonePage.Items; CurrentPage = zonePage.Page; TotalCount = zonePage.TotalCount;
            TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
            Admins = (await adminsTask ?? throw new JsonException("The available administrator list was empty.")).Items;
            ToastMessage = TempData["ZoneToast"] as string;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            logger.LogError(ex, "Unable to load enterprise zone management data.");
            PageError = "Zone management is temporarily unavailable.";
        }
    }

    private async Task<IActionResult> SignInRedirectAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToPage("/Auth/Login");
    }
    private static async Task<string?> ReadMessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return (await response.Content.ReadFromJsonAsync<ApiMessage>(ct))?.Message; }
        catch (JsonException) { return null; }
    }

    public sealed class ZoneInput
    {
        public Guid? Id { get; set; }
        [Required, StringLength(32, MinimumLength = 2)] public string Code { get; set; } = "";
        [Required, StringLength(160, MinimumLength = 2)] public string Name { get; set; } = "";
        [Required, StringLength(120, MinimumLength = 2)] public string City { get; set; } = "";
        [Required, StringLength(120, MinimumLength = 2)] public string State { get; set; } = "";
        [Required, RegularExpression("^\\d{6}$", ErrorMessage = "Enter a 6 digit pincode.")] public string Pincode { get; set; } = "";
        [StringLength(500)] public string Description { get; set; } = "";
        [Range(-90, 90)] public double? Latitude { get; set; }
        [Range(-180, 180)] public double? Longitude { get; set; }
        public Guid? AdminId { get; set; }
        public Guid ConcurrencyStamp { get; set; }
        public bool IsActive { get; set; } = true;
    }
    public sealed record ZoneEntry(Guid Id, string Code, string Name, string City, string State, bool IsActive, int MeterCount, double? Latitude, double? Longitude, string Pincode, string Description, Guid ConcurrencyStamp, Guid? AdminId, string? AdminName, int CustomerCount);
    public sealed record UserEntry(Guid Id, string FullName, string Email, string Role, bool IsActive, Guid? ZoneId);
    private sealed record ApiMessage(string? Message);
}
