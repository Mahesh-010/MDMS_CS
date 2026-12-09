using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace MDMS.Web.Pages.Enterprise;

public sealed class AuditModel(
    IHttpClientFactory httpClientFactory,
    ILogger<AuditModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    private const int PageSize = 50;
    public IReadOnlyList<AuditEntry> Entries { get; private set; } = [];
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; } = 1;
    public int TotalCount { get; private set; }
    public string Search { get; private set; } = "";
    public string UserFilter { get; private set; } = "";
    public string ActionFilter { get; private set; } = "";
    public string ResourceFilter { get; private set; } = "";
    public string StatusFilter { get; private set; } = "";
    public DateOnly? From { get; private set; }
    public DateOnly? To { get; private set; }
    public string SortBy { get; private set; } = "occurredAt";
    public string SortDirection { get; private set; } = "desc";
    public string? FilterError { get; private set; }

    public async Task OnGetAsync([FromQuery(Name = "pageNumber")] int page = 1, string? search = null, string? user = null, string? action = null,
        string? resource = null, string? status = null, DateOnly? from = null, DateOnly? to = null,
        string sortBy = "occurredAt", string sortDirection = "desc", CancellationToken cancellationToken = default)
    {
        SetFilters(search, user, action, resource, status, from, to, sortBy, sortDirection);
        if (HasInvalidDateRange()) return;
        var route = BuildApiRoute($"page={Math.Max(1, page)}&pageSize={PageSize}");
        var result = await GetApiAsync<MDMS.Web.Models.PagedResponse<AuditEntry>>(route, cancellationToken);
        Entries = result?.Items ?? [];
        CurrentPage = result?.Page ?? 1;
        TotalCount = result?.TotalCount ?? 0;
        TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
    }

    public Task<IActionResult> OnGetExportCsvAsync(string? search, string? user, string? action, string? resource,
        string? status, DateOnly? from, DateOnly? to, string sortBy = "occurredAt", string sortDirection = "desc",
        CancellationToken cancellationToken = default) =>
        ExportAsync("csv", search, user, action, resource, status, from, to, sortBy, sortDirection, cancellationToken);

    public Task<IActionResult> OnGetExportPdfAsync(string? search, string? user, string? action, string? resource,
        string? status, DateOnly? from, DateOnly? to, string sortBy = "occurredAt", string sortDirection = "desc",
        CancellationToken cancellationToken = default) =>
        ExportAsync("pdf", search, user, action, resource, status, from, to, sortBy, sortDirection, cancellationToken);

    private async Task<IActionResult> ExportAsync(string format, string? search, string? user, string? action,
        string? resource, string? status, DateOnly? from, DateOnly? to, string sortBy, string sortDirection,
        CancellationToken cancellationToken)
    {
        SetFilters(search, user, action, resource, status, from, to, sortBy, sortDirection);
        if (HasInvalidDateRange()) return BadRequest(FilterError ?? "The start date must be on or before the end date.");
        try
        {
            using var client = CreateApiClient();
            using var response = await client.GetAsync(BuildApiRoute($"export.{format}"), cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToPage("/Auth/Login");
            }
            if (!response.IsSuccessStatusCode)
            {
                PageError = "The audit log export could not be created.";
                await LoadPageAfterExportFailureAsync(cancellationToken);
                return Page();
            }
            return File(await response.Content.ReadAsByteArrayAsync(cancellationToken),
                format == "pdf" ? "application/pdf" : "text/csv; charset=utf-8", $"audit-logs.{format}");
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not create an audit log export.");
            PageError = "The audit log export is temporarily unavailable.";
            await LoadPageAfterExportFailureAsync(cancellationToken);
            return Page();
        }
    }

    private async Task LoadPageAfterExportFailureAsync(CancellationToken cancellationToken) =>
        await OnGetAsync(search: Search, user: UserFilter, action: ActionFilter, resource: ResourceFilter,
            status: StatusFilter, from: From, to: To, sortBy: SortBy, sortDirection: SortDirection,
            cancellationToken: cancellationToken);

    private void SetFilters(string? search, string? user, string? action, string? resource, string? status,
        DateOnly? from, DateOnly? to, string sortBy, string sortDirection)
    {
        Search = search?.Trim() ?? "";
        UserFilter = user?.Trim() ?? "";
        ActionFilter = action?.Trim() ?? "";
        ResourceFilter = resource?.Trim() ?? "";
        StatusFilter = status?.Trim() ?? "";
        From = from;
        To = to;
        SortBy = sortBy is "occurredAt" or "user" or "action" or "resource" or "status" or "entityId" ? sortBy : "occurredAt";
        SortDirection = sortDirection is "asc" or "desc" ? sortDirection : "desc";
    }

    private bool HasInvalidDateRange()
    {
        if (From is DateOnly start && To is DateOnly end && start > end)
        {
            FilterError = "The start date must be on or before the end date.";
            return true;
        }
        return false;
    }

    private string BuildApiRoute(string endpointAndQuery)
    {
        var query = new List<string>();
        Add("search", Search); Add("user", UserFilter); Add("action", ActionFilter);
        Add("resource", ResourceFilter); Add("status", StatusFilter);
        Add("from", From?.ToString("yyyy-MM-dd")); Add("to", To?.ToString("yyyy-MM-dd"));
        Add("sortBy", SortBy); Add("sortDirection", SortDirection);
        if (!string.IsNullOrWhiteSpace(endpointAndQuery)) query.Insert(0, endpointAndQuery);
        if (endpointAndQuery.StartsWith("export.", StringComparison.Ordinal))
            return "api/audit-logs/" + endpointAndQuery + (query.Count == 0 ? "" : "?" + string.Join("&", query));
        if (!string.IsNullOrWhiteSpace(endpointAndQuery)) query.Insert(0, endpointAndQuery);
        return "api/audit-logs" + (query.Count == 0 ? "" : "?" + string.Join("&", query));

        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) query.Add(Uri.EscapeDataString(key) + "=" + Uri.EscapeDataString(value));
        }
    }

    public string ExportUrl(string format)
    {
        var query = new List<string>();
        Add("search", Search); Add("user", UserFilter); Add("action", ActionFilter);
        Add("resource", ResourceFilter); Add("status", StatusFilter);
        Add("from", From?.ToString("yyyy-MM-dd")); Add("to", To?.ToString("yyyy-MM-dd"));
        Add("sortBy", SortBy); Add("sortDirection", SortDirection);
        var handler = format == "csv" ? "ExportCsv" : "ExportPdf";
        return "/Enterprise/Audit?handler=" + handler + (query.Count == 0 ? "" : "&" + string.Join("&", query));

        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) query.Add(Uri.EscapeDataString(key) + "=" + Uri.EscapeDataString(value));
        }
    }

    public sealed record AuditEntry(Guid Id, Guid? UserId, string? UserName, string Action,
        string EntityType, string EntityId, string Status, DateTimeOffset OccurredAtUtc);
}
