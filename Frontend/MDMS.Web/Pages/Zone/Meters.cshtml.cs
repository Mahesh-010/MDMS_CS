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

    public List<Guid> MeterIds { get; set; } = [];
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
    public BulkRequestEntry? BulkRequest { get; private set; }
    public IReadOnlyList<MeterEntry> Meters { get; private set; } = [];
    public IReadOnlyList<CustomerEntry> Customers { get; private set; } = [];
    public IReadOnlyList<ZoneEntry> Zones { get; private set; } = [];

    public async Task OnGetAsync(
        string? search,
        string? status,
        int currentPage = 1,
        bool add = false,
        Guid? editId = null,
        Guid? requestId = null,
        CancellationToken cancellationToken = default)
    {
        await LoadPageAsync(search, status, currentPage, add, editId, cancellationToken, requestId);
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

    public async Task<IActionResult> OnGetExportCsvAsync(string? search, string? status, CancellationToken cancellationToken)
    {
        using var client = CreateApiClient();
        var route = "api/meters/export.csv";
        var filters = new List<string>();
        if (!string.IsNullOrWhiteSpace(search)) filters.Add("search=" + Uri.EscapeDataString(search.Trim()));
        if (status is "Active" or "Pending" or "Deactivated") filters.Add("status=" + status);
        if (filters.Count > 0) route += "?" + string.Join("&", filters);
        using var response = await client.GetAsync(route, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToPage("/Auth/Login");
        }
        if (!response.IsSuccessStatusCode)
        {
            PageError = "The meter export could not be generated.";
            await LoadPageAsync(search, status, 1, false, null, cancellationToken);
            return Page();
        }
        return File(await response.Content.ReadAsByteArrayAsync(cancellationToken), "text/csv; charset=utf-8", "meters.csv");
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

    public async Task<IActionResult> OnPostBulkDeactivateAsync(
        List<Guid>? meterIds,
        string? search,
        string? status,
        int currentPage = 1,
        CancellationToken cancellationToken = default)
    {
        var selectedIds = meterIds?.Distinct().ToArray() ?? [];
        if (selectedIds.Length is < 1 or > 100)
        {
            PageError = "Select between 1 and 100 meters to deactivate.";
            await LoadPageAsync(search, status, currentPage, false, null, cancellationToken);
            return Page();
        }

        using var client = CreateApiClient();
        using var response = await client.PostAsJsonAsync(
            "api/meters/bulk-deactivate",
            new { MeterIds = selectedIds },
            cancellationToken);
        if (await HandleMutationFailureAsync(response, cancellationToken) is IActionResult failure)
        {
            await LoadPageAsync(search, status, currentPage, false, null, cancellationToken);
            return failure;
        }

        return RedirectToPage(new { search, status, currentPage, notice = "bulk-status" });
    }

    public async Task<IActionResult> OnPostQueueCommandAsync(List<Guid>? meterIds, string command, string? search, string? status, int currentPage = 1, CancellationToken cancellationToken = default)
    {
        var selectedIds = meterIds?.Distinct().ToArray() ?? [];
        if (selectedIds.Length is < 1 or > 100 || command is not ("Ping Meter" or "Request Latest Reading"))
        {
            PageError = "Select 1–100 meters and a valid command.";
            await LoadPageAsync(search, status, currentPage, false, null, cancellationToken);
            return Page();
        }
        using var client = CreateApiClient();
        using var response = await client.PostAsJsonAsync("api/meters/bulk-commands", new { MeterIds = selectedIds, Command = command }, cancellationToken);
        if (await HandleMutationFailureAsync(response, cancellationToken) is IActionResult failure)
        {
            await LoadPageAsync(search, status, currentPage, false, null, cancellationToken);
            return failure;
        }
        var result = await response.Content.ReadFromJsonAsync<BulkQueueResponse>(cancellationToken);
        return RedirectToPage(new { search, status, currentPage, notice = "command-queued", requestId = result?.RequestId });
    }

    private async Task LoadPageAsync(
        string? search,
        string? status,
        int currentPage,
        bool add,
        Guid? editId,
        CancellationToken cancellationToken,
        Guid? requestId = null)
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
            "bulk-status" => "Selected meters were deactivated.",
            "command-queued" => "Meter command request queued.",
            _ => null
        };

        try
        {
            using var client = CreateApiClient();
            var escapedSearch = Uri.EscapeDataString(Search);
            var meterRoute = $"api/meters?page={Math.Max(1, currentPage)}&pageSize={PageSizeValue}&sortBy=serialNumber&sortDirection=asc&search={escapedSearch}";
            if (Status != "All") meterRoute += $"&status={Uri.EscapeDataString(Status)}";
            var metersTask = GetMeterPageAsync(client, meterRoute, cancellationToken);
            if (requestId is Guid bulkId)
                BulkRequest = await client.GetFromJsonAsync<BulkRequestEntry>($"api/meters/bulk-commands/{bulkId}", cancellationToken);
            var customersRoute = User.IsInRole("EnterpriseAdmin") && ZoneId is Guid requestedZoneId
                ? $"api/zone-customers?zoneId={requestedZoneId}&pageSize=100"
                : "api/zone-customers?pageSize=100";
            var customersTask = client.GetFromJsonAsync<PagedResponse<CustomerEntry>>(customersRoute, cancellationToken);
            var zonesTask = User.IsInRole("EnterpriseAdmin")
                ? client.GetFromJsonAsync<PagedResponse<ZoneEntry>>("api/zones?pageSize=100", cancellationToken)
                : Task.FromResult<PagedResponse<ZoneEntry>?>(new([], 1, 100, 0));
            await Task.WhenAll(metersTask, customersTask, zonesTask);

            var meterPage = await metersTask;
            var meters = meterPage.Items;
            Customers = (await customersTask ?? throw new JsonException("The customer response was empty.")).Items
                .Where(customer => customer.IsActive)
                .OrderBy(customer => customer.FullName)
                .ToArray();
            Zones = (await zonesTask ?? new PagedResponse<ZoneEntry>([], 1, 100, 0)).Items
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

            TotalCount = meterPage.TotalCount;
            TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSizeValue));
            CurrentPage = Math.Clamp(currentPage, 1, TotalPages);
            Meters = meters;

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

    private static async Task<MeterPage> GetMeterPageAsync(HttpClient client, string route, CancellationToken ct)
    {
        using var response = await client.GetAsync(route, ct);
        response.EnsureSuccessStatusCode();
        var items = await response.Content.ReadFromJsonAsync<List<MeterEntry>>(ct)
            ?? throw new JsonException("The meter response was empty.");
        var total = response.Headers.TryGetValues("X-Total-Count", out var values)
            && int.TryParse(values.FirstOrDefault(), out var count) ? count : items.Count;
        return new MeterPage(items, total);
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

    private sealed record MeterPage(IReadOnlyList<MeterEntry> Items, int TotalCount);

    public sealed record CustomerEntry(
        Guid Id,
        string FullName,
        string Email,
        bool IsActive,
        Guid? ZoneId,
        string? ZoneName,
        int MeterCount);
    public sealed record ZoneEntry(Guid Id, string Code, string Name, string City, string State, bool IsActive, int MeterCount);
    public sealed record BulkQueueResponse(Guid RequestId, int Queued, IReadOnlyList<Guid> CommandIds);
    public sealed record BulkRequestEntry(Guid Id, string Command, string Status, int TotalCommands, int SucceededCommands, int FailedCommands, DateTimeOffset RequestedAtUtc, DateTimeOffset? CompletedAtUtc, IReadOnlyList<BulkCommandEntry> Commands);
    public sealed record BulkCommandEntry(Guid Id, Guid MeterId, string MeterSerialNumber, string Command, string Status, DateTimeOffset RequestedAtUtc, DateTimeOffset? CompletedAtUtc, string? ErrorMessage);
    private sealed record ApiError(string? Message);
}
