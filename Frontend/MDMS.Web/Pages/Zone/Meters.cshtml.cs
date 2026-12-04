using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class MetersModel(
    IHttpClientFactory httpClientFactory,
    ILogger<MetersModel> logger) : PageModel
{
    private const int PageSizeValue = 10;

    [BindProperty]
    [Required, StringLength(64, MinimumLength = 2)]
    public string NewMeterId { get; set; } = "";

    [BindProperty]
    [Required]
    public Guid? OwnerId { get; set; }

    [BindProperty]
    public Guid? ZoneId { get; set; }

    [BindProperty]
    [Required, StringLength(320, MinimumLength = 5)]
    public string Address { get; set; } = "";

    [BindProperty]
    [Required]
    public DateOnly InstalledOn { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [BindProperty]
    [Required, RegularExpression("^(Active|Pending|Deactivated)$")]
    public string NewStatus { get; set; } = "Active";

    [BindProperty]
    [Required, StringLength(320, MinimumLength = 5)]
    public string EditAddress { get; set; } = "";

    [BindProperty]
    [Required, RegularExpression("^(Active|Pending|Deactivated)$")]
    public string EditStatus { get; set; } = "Active";

    public string Search { get; private set; } = "";
    public string Status { get; private set; } = "All";
    public string ZoneName { get; private set; } = "Assigned zone";
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; }
    public int TotalCount { get; private set; }
    public int PageSize => PageSizeValue;
    public bool ShowAddForm { get; private set; }
    public Guid? EditId { get; private set; }
    public string? PageError { get; private set; }
    public string? SuccessNotice { get; private set; }
    public IReadOnlyList<MeterEntry> Meters { get; private set; } = [];
    public IReadOnlyList<CustomerEntry> Customers { get; private set; } = [];
    public IReadOnlyList<ZoneEntry> Zones { get; private set; } = [];

    public async Task OnGetAsync(
        string? search,
        string? status,
        int currentPage = 1,
        bool add = false,
        Guid? editId = null,
        CancellationToken cancellationToken = default)
    {
        await LoadPageAsync(search, status, currentPage, add, editId, cancellationToken);
    }

    public async Task<IActionResult> OnPostCreateAsync(CancellationToken cancellationToken)
    {
        ModelState.Clear();
        if (string.IsNullOrWhiteSpace(NewMeterId) || NewMeterId.Trim().Length is < 2 or > 64)
        {
            ModelState.AddModelError(nameof(NewMeterId), "Enter a serial number between 2 and 64 characters.");
        }

        if (OwnerId is null || OwnerId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(OwnerId), "Select a customer.");
        }

        if (string.IsNullOrWhiteSpace(Address) || Address.Trim().Length is < 5 or > 320)
        {
            ModelState.AddModelError(nameof(Address), "Enter an address between 5 and 320 characters.");
        }

        if (InstalledOn == default || InstalledOn > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            ModelState.AddModelError(nameof(InstalledOn), "Choose a valid installation date no later than today.");
        }

        if (NewStatus is not ("Active" or "Pending" or "Deactivated"))
        {
            ModelState.AddModelError(nameof(NewStatus), "Choose a valid meter status.");
        }

        if (!ModelState.IsValid)
        {
            await LoadPageAsync(null, null, 1, true, null, cancellationToken);
            return Page();
        }

        using var client = CreateApiClient();
        using var response = await client.PostAsJsonAsync("api/meters", new
        {
            SerialNumber = NewMeterId,
            OwnerId,
            ZoneId,
            Address,
            InstalledOn,
            Status = NewStatus
        }, cancellationToken);

        if (await HandleMutationFailureAsync(response, cancellationToken) is IActionResult failure)
        {
            await LoadPageAsync(null, null, 1, true, null, cancellationToken);
            return failure;
        }

        return RedirectToPage(new { notice = "created" });
    }

    public async Task<IActionResult> OnPostUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        ModelState.Clear();
        if (string.IsNullOrWhiteSpace(EditAddress) || EditAddress.Trim().Length is < 5 or > 320)
        {
            ModelState.AddModelError(nameof(EditAddress), "Enter an address between 5 and 320 characters.");
        }

        if (EditStatus is not ("Active" or "Pending" or "Deactivated"))
        {
            ModelState.AddModelError(nameof(EditStatus), "Choose a valid meter status.");
        }

        if (!ModelState.IsValid)
        {
            await LoadPageAsync(null, null, 1, false, id, cancellationToken);
            return Page();
        }

        using var client = CreateApiClient();
        using var response = await client.PutAsJsonAsync(
            $"api/meters/{id}",
            new { Address = EditAddress, Status = EditStatus },
            cancellationToken);

        if (await HandleMutationFailureAsync(response, cancellationToken) is IActionResult failure)
        {
            await LoadPageAsync(null, null, 1, false, id, cancellationToken);
            return failure;
        }

        return RedirectToPage(new { notice = "updated" });
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(
        Guid id,
        string status,
        CancellationToken cancellationToken)
    {
        using var client = CreateApiClient();
        using var response = await client.PatchAsJsonAsync(
            $"api/meters/{id}/status",
            new { Status = status },
            cancellationToken);

        if (await HandleMutationFailureAsync(response, cancellationToken) is IActionResult failure)
        {
            await LoadPageAsync(null, null, 1, false, null, cancellationToken);
            return failure;
        }

        return RedirectToPage(new { notice = "status" });
    }

    private async Task LoadPageAsync(
        string? search,
        string? status,
        int currentPage,
        bool add,
        Guid? editId,
        CancellationToken cancellationToken)
    {
        Search = search?.Trim() ?? "";
        Status = status is "Active" or "Deactivated" or "Pending" ? status : "All";
        ShowAddForm = add;
        EditId = editId;

        var notice = Request.Query["notice"].ToString();
        SuccessNotice = notice switch
        {
            "created" => "Meter added successfully.",
            "updated" => "Meter details updated successfully.",
            "status" => "Meter status updated successfully.",
            _ => null
        };

        try
        {
            using var client = CreateApiClient();
            var metersTask = client.GetFromJsonAsync<List<MeterEntry>>("api/meters", cancellationToken);
            var customersRoute = User.IsInRole("EnterpriseAdmin") && ZoneId is Guid requestedZoneId
                ? $"api/zone-customers?zoneId={requestedZoneId}"
                : "api/zone-customers";
            var customersTask = client.GetFromJsonAsync<List<CustomerEntry>>(customersRoute, cancellationToken);
            var zonesTask = User.IsInRole("EnterpriseAdmin")
                ? client.GetFromJsonAsync<List<ZoneEntry>>("api/zones", cancellationToken)
                : Task.FromResult<List<ZoneEntry>?>([]);
            await Task.WhenAll(metersTask, customersTask, zonesTask);

            var meters = await metersTask ?? throw new JsonException("The meter response was empty.");
            Customers = (await customersTask ?? throw new JsonException("The customer response was empty."))
                .Where(customer => customer.IsActive)
                .OrderBy(customer => customer.FullName)
                .ToArray();
            Zones = (await zonesTask ?? [])
                .Where(zone => zone.IsActive)
                .OrderBy(zone => zone.Name)
                .ToArray();

            var zoneNames = meters.Select(meter => meter.ZoneName).Distinct(StringComparer.Ordinal).ToArray();
            ZoneName = zoneNames.Length switch
            {
                0 => "Assigned zone",
                1 => zoneNames[0],
                _ => "all service zones"
            };

            var matches = meters
                .Where(meter => Status == "All" || meter.Status == Status)
                .Where(meter => Search.Length == 0
                    || meter.SerialNumber.Contains(Search, StringComparison.OrdinalIgnoreCase)
                    || meter.OwnerName.Contains(Search, StringComparison.OrdinalIgnoreCase)
                    || meter.Address.Contains(Search, StringComparison.OrdinalIgnoreCase))
                .OrderBy(meter => meter.SerialNumber, StringComparer.Ordinal)
                .ToArray();

            TotalCount = matches.Length;
            TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSizeValue));
            CurrentPage = Math.Clamp(currentPage, 1, TotalPages);
            Meters = matches.Skip((CurrentPage - 1) * PageSizeValue).Take(PageSizeValue).ToArray();

            if (editId is Guid meterId)
            {
                var meter = meters.SingleOrDefault(item => item.Id == meterId);
                if (meter is not null && !Request.Method.Equals("POST", StringComparison.OrdinalIgnoreCase))
                {
                    EditAddress = meter.Address;
                    EditStatus = meter.Status;
                }
            }
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not load Zone Meter Management data.");
            PageError = "Meter management data is temporarily unavailable.";
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid Zone Meter Management data.");
            PageError = "Meter management data is temporarily unavailable.";
        }
    }

    private async Task<IActionResult?> HandleMutationFailureAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }

        if (response.IsSuccessStatusCode)
        {
            return null;
        }

        try
        {
            var error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
            PageError = error?.Message ?? "The meter change could not be saved.";
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "The MDMS API returned an unreadable meter mutation error.");
            PageError = "The meter change could not be saved.";
        }

        return Page();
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

    public sealed record MeterEntry(
        Guid Id,
        string SerialNumber,
        Guid OwnerId,
        string OwnerName,
        Guid ZoneId,
        string ZoneName,
        string Address,
        string Status,
        DateOnly InstalledOn,
        DateTimeOffset? LastReadAtUtc,
        decimal? LatestConsumptionKwh);

    public sealed record CustomerEntry(
        Guid Id,
        string FullName,
        string Email,
        bool IsActive,
        Guid? ZoneId,
        string? ZoneName,
        int MeterCount);
    public sealed record ZoneEntry(Guid Id, string Code, string Name, string City, string State, bool IsActive, int MeterCount);
    private sealed record ApiError(string? Message);
}
