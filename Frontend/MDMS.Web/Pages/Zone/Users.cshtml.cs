using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class UsersModel(
    IHttpClientFactory httpClientFactory,
    ILogger<UsersModel> logger) : PageModel
{
    public string Search { get; private set; } = "";
    public Guid? SelectedUserId { get; private set; }
    public IReadOnlyList<CustomerEntry> Customers { get; private set; } = [];
    public CustomerEntry? SelectedCustomer { get; private set; }
    public IReadOnlyList<MeterEntry> CustomerMeters { get; private set; } = [];
    public string ZoneName { get; private set; } = "assigned zone";
    public string? PageError { get; private set; }
    public string? SuccessNotice { get; private set; }

    [BindProperty]
    public CreateCustomerInput Input { get; set; } = new();

    public async Task OnGetAsync(string? search, Guid? userId, string? notice, CancellationToken cancellationToken)
    {
        Search = search?.Trim() ?? "";
        SelectedUserId = userId;
        SuccessNotice = notice switch
        {
            "status" => "Customer account status updated.",
            "created" => "Customer account created. An account setup email has been queued.",
            _ => null
        };

        try
        {
            using var client = CreateApiClient();
            var customersTask = client.GetFromJsonAsync<List<CustomerEntry>>("api/zone-customers", cancellationToken);
            var metersTask = client.GetFromJsonAsync<List<MeterEntry>>("api/meters", cancellationToken);
            await Task.WhenAll(customersTask, metersTask);

            var allCustomers = await customersTask
                ?? throw new JsonException("The customer response was empty.");
            var meters = await metersTask
                ?? throw new JsonException("The meter response was empty.");
            var zoneNames = meters.Select(meter => meter.ZoneName).Distinct(StringComparer.Ordinal).ToArray();
            ZoneName = zoneNames.Length switch
            {
                0 => "assigned zone",
                1 => zoneNames[0],
                _ => "all service zones"
            };

            Customers = allCustomers
                .Where(customer => Search.Length == 0
                    || customer.Id.ToString().Contains(Search, StringComparison.OrdinalIgnoreCase)
                    || customer.FullName.Contains(Search, StringComparison.OrdinalIgnoreCase)
                    || customer.Email.Contains(Search, StringComparison.OrdinalIgnoreCase))
                .OrderBy(customer => customer.FullName)
                .ToArray();
            SelectedCustomer = Customers.FirstOrDefault(customer => customer.Id == SelectedUserId);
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

    public async Task<IActionResult> OnPostCreateCustomerAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            await OnGetAsync(null, null, null, cancellationToken);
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
                await OnGetAsync(null, null, null, cancellationToken);
                return Page();
            }

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<ApiError>(cancellationToken);
                PageError = error?.Message ?? error?.Detail ?? "The customer account could not be created.";
                await OnGetAsync(null, null, null, cancellationToken);
                return Page();
            }

            return RedirectToPage(new { notice = "created" });
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not create a zone customer.");
            PageError = "Customer account creation is temporarily unavailable.";
            await OnGetAsync(null, null, null, cancellationToken);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostUpdateStatusAsync(
        Guid id,
        bool isActive,
        string? search,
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

            await OnGetAsync(search, id, null, cancellationToken);
            return Page();
        }

        return RedirectToPage(new { search, userId = id, notice = "status" });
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
