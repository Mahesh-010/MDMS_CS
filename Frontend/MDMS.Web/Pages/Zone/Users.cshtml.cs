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

public sealed class UsersModel(
    IHttpClientFactory httpClientFactory,
    ILogger<UsersModel> logger) : PageModel
{
    public string Search { get; private set; } = "";
    public string NameFilter { get; private set; } = "";
    public string EmailFilter { get; private set; } = "";
    public string StatusFilter { get; private set; } = "";
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; } = 1;
    public int TotalCount { get; private set; }
    public const int PageSize = 25;
    public Guid? SelectedUserId { get; private set; }
    public IReadOnlyList<CustomerEntry> Customers { get; private set; } = [];
    public CustomerEntry? SelectedCustomer { get; private set; }
    public IReadOnlyList<MeterEntry> CustomerMeters { get; private set; } = [];
    public string ZoneName { get; private set; } = "assigned zone";
    public string? PageError { get; private set; }
    public string? SuccessNotice { get; private set; }
    public bool EditCustomerModalOpen { get; private set; }
    public string EditFullName { get; private set; } = "";
    public string? EditCustomerError { get; private set; }

    [BindProperty]
    public CreateCustomerInput Input { get; set; } = new();

    public async Task OnGetAsync(string? search, string? name, string? email, string? status, [FromQuery(Name = "pageNumber")] int page = 1, Guid? userId = null, string? notice = null, CancellationToken cancellationToken = default, bool edit = false)
    {
        Search = search?.Trim() ?? "";
        NameFilter = name?.Trim() ?? "";
        EmailFilter = email?.Trim() ?? "";
        StatusFilter = status is "active" or "inactive" ? status : "";
        SelectedUserId = userId;
        SuccessNotice = notice switch
        {
            "status" => "Customer account status updated.",
            "created" => "Customer account created. An account setup email has been queued.",
            "updated" => "Customer details updated.",
            _ => null
        };

        try
        {
            using var client = CreateApiClient();
            var query = $"api/zone-customers?page={Math.Max(1, page)}&pageSize={PageSize}&sortBy=name&sortDirection=asc";
            if (Search.Length > 0) query += $"&search={Uri.EscapeDataString(Search)}";
            if (NameFilter.Length > 0) query += $"&name={Uri.EscapeDataString(NameFilter)}";
            if (EmailFilter.Length > 0) query += $"&email={Uri.EscapeDataString(EmailFilter)}";
            if (StatusFilter.Length > 0) query += $"&status={StatusFilter}";
            var customersTask = client.GetFromJsonAsync<PagedResponse<CustomerEntry>>(query, cancellationToken);
            var metersTask = client.GetFromJsonAsync<List<MeterEntry>>("api/meters", cancellationToken);
            await Task.WhenAll(customersTask, metersTask);

            var customerPage = await customersTask
                ?? throw new JsonException("The customer response was empty.");
            var allCustomers = customerPage.Items;
            var meters = await metersTask
                ?? throw new JsonException("The meter response was empty.");
            var zoneNames = meters.Select(meter => meter.ZoneName).Distinct(StringComparer.Ordinal).ToArray();
            ZoneName = zoneNames.Length switch
            {
                0 => "assigned zone",
                1 => zoneNames[0],
                _ => "all service zones"
            };

            Customers = allCustomers;
            CurrentPage = customerPage.Page;
            TotalCount = customerPage.TotalCount;
            TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
            SelectedCustomer = Customers.FirstOrDefault(customer => customer.Id == SelectedUserId);
            EditCustomerModalOpen = edit && SelectedCustomer is not null;
            EditFullName = SelectedCustomer?.FullName ?? "";
            CustomerMeters = SelectedCustomer is null
                ? []
                : meters.Where(meter => meter.OwnerId == SelectedCustomer.Id).OrderBy(meter => meter.SerialNumber).ToArray();
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not load zone customer records.");
            PageError = "Customer records are temporarily unavailable.";
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid zone customer data.");
            PageError = "Customer records are temporarily unavailable.";
        }
    }

    public async Task<IActionResult> OnPostUpdateCustomerAsync(
        Guid id,
        string? fullName,
        string? search,
        string? name,
        string? email,
        string? status,
        [FromQuery(Name = "pageNumber")] int page,
        CancellationToken cancellationToken)
    {
        EditFullName = fullName?.Trim() ?? "";
        if (EditFullName.Length is < 2 or > 160)
        {
            EditCustomerError = "Enter a customer name between 2 and 160 characters.";
            await OnGetAsync(search, name, email, status, page, id, cancellationToken: cancellationToken, edit: true);
            EditFullName = fullName ?? "";
            return Page();
        }

        try
        {
            using var client = CreateApiClient();
            using var response = await client.PutAsJsonAsync(
                $"api/zone-customers/{id}",
                new { FullName = EditFullName },
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToPage("/Auth/Login");
            }

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
                EditCustomerError = error?.Message ?? error?.Detail ?? "Customer details could not be updated.";
                await OnGetAsync(search, name, email, status, page, id, cancellationToken: cancellationToken, edit: true);
                EditFullName = fullName ?? "";
                return Page();
            }

            return RedirectToPage(new { search, name, email, status, page, userId = id, notice = "updated" });
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not update zone customer {CustomerId}.", id);
            EditCustomerError = "Customer details are temporarily unavailable.";
            await OnGetAsync(search, name, email, status, page, id, cancellationToken: cancellationToken, edit: true);
            EditFullName = fullName ?? "";
            return Page();
        }
    }

    public async Task<IActionResult> OnPostCreateCustomerAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            await OnGetAsync(null, null, null, null, 1, null, null, cancellationToken);
            return Page();
        }

        try
        {
            using var client = CreateApiClient();
            using var response = await client.PostAsJsonAsync(
                "api/zone-customers",
                new { Input.FullName, Input.Email },
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToPage("/Auth/Login");
            }

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                ModelState.AddModelError("Input.Email", "An account with that email already exists.");
                await OnGetAsync(null, null, null, null, 1, null, null, cancellationToken);
                return Page();
            }

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
                PageError = error?.Message ?? error?.Detail ?? "The customer account could not be created.";
                await OnGetAsync(null, null, null, null, 1, null, null, cancellationToken);
                return Page();
            }

            return RedirectToPage(new { notice = "created" });
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not create a zone customer.");
            PageError = "Customer account creation is temporarily unavailable.";
            await OnGetAsync(null, null, null, null, 1, null, null, cancellationToken);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(
        Guid id,
        bool isActive,
        string? search,
        string? name,
        string? email,
        string? status,
        [FromQuery(Name = "pageNumber")] int page,
        CancellationToken cancellationToken)
    {
        using var client = CreateApiClient();
        using var response = await client.PatchAsJsonAsync(
            $"api/zone-customers/{id}/status",
            new { IsActive = isActive },
            cancellationToken);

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
                PageError = error?.Message ?? "The customer account status could not be updated.";
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "The MDMS API returned an unreadable customer-status error.");
                PageError = "The customer account status could not be updated.";
            }

            await OnGetAsync(search, name, email, status, page, id, null, cancellationToken);
            return Page();
        }

        return RedirectToPage(new { search, name, email, status, page, userId = id, notice = "status" });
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

    public sealed record CustomerEntry(
        Guid Id,
        string FullName,
        string Email,
        bool IsActive,
        Guid? ZoneId,
        string? ZoneName,
        int MeterCount);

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

    public sealed class CreateCustomerInput
    {
        [System.ComponentModel.DataAnnotations.Required]
        [System.ComponentModel.DataAnnotations.StringLength(160, MinimumLength = 2)]
        public string FullName { get; set; } = "";

        [System.ComponentModel.DataAnnotations.Required]
        [System.ComponentModel.DataAnnotations.EmailAddress]
        [System.ComponentModel.DataAnnotations.StringLength(320)]
        public string Email { get; set; } = "";
    }

    private sealed record ApiError(string? Message, string? Detail);
}
