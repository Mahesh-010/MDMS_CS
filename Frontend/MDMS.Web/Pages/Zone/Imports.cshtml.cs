using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class ImportsModel(IHttpClientFactory clients, ILogger<ImportsModel> logger) : PageModel
{
    [BindProperty] public IFormFile? Upload { get; set; }
    [BindProperty] public Guid? PreviewId { get; set; }
    [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "customers";
    public CustomerImportPreview? Preview { get; private set; }
    public MeterImportPreview? MeterPreview { get; private set; }
    public string? PageError { get; private set; }

    public Task<IActionResult> OnPostPreviewAsync(CancellationToken ct) { Tab = "customers"; return SubmitAsync(false, false, ct); }
    public Task<IActionResult> OnPostCommitAsync(CancellationToken ct) { Tab = "customers"; return SubmitAsync(false, true, ct); }
    public Task<IActionResult> OnPostPreviewMetersAsync(CancellationToken ct) { Tab = "meters"; return SubmitAsync(true, false, ct); }
    public Task<IActionResult> OnPostCommitMetersAsync(CancellationToken ct) { Tab = "meters"; return SubmitAsync(true, true, ct); }

    public IActionResult OnGetMeterTemplate()
    {
        var csv = "serialNumber,ownerEmail,address,tariffCategory,installedOn,status\r\nMT-10001,customer@example.com,12 Main Street,Residential,2026-01-15,Active\r\n";
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv; charset=utf-8", "meters-template.csv");
    }

    public async Task<IActionResult> OnGetErrorsAsync(Guid previewId, string type, CancellationToken ct)
    {
        using var client = CreateApiClient();
        using var response = await client.GetAsync($"api/imports/{previewId:D}/errors.csv", ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) return await RedirectToLoginAsync();
        if (!response.IsSuccessStatusCode) { PageError = "The CSV error report could not be downloaded."; Tab = type; return Page(); }
        return File(await response.Content.ReadAsByteArrayAsync(ct), "text/csv; charset=utf-8", $"import-errors-{previewId:N}.csv");
    }

    private async Task<IActionResult> SubmitAsync(bool meters, bool commit, CancellationToken ct)
    {
        if (Upload is null || Upload.Length == 0)
        {
            PageError = "Choose a CSV file to upload.";
            return Page();
        }
        if (commit && PreviewId is null)
        {
            PageError = "Preview the CSV before committing it.";
            return Page();
        }

        using var client = CreateApiClient();
        using var form = new MultipartFormDataContent();
        await using var stream = Upload.OpenReadStream();
        using var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", Path.GetFileName(Upload.FileName));
        var route = meters ? "api/imports/meters/preview" : "api/imports/customers/preview";
        if (commit) route += $"?commit=true&previewId={PreviewId:D}";
        try
        {
            using var response = await client.PostAsync(route, form, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized) return await RedirectToLoginAsync();
            if (response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                if (meters)
                {
                    if (response.IsSuccessStatusCode || body.Contains("PreviewId", StringComparison.OrdinalIgnoreCase))
                    {
                        MeterPreview = JsonSerializer.Deserialize<MeterImportPreview>(body, JsonOptions);
                        if (MeterPreview?.PreviewId is Guid id) PreviewId = id;
                    }
                }
                else if (response.IsSuccessStatusCode || body.Contains("PreviewId", StringComparison.OrdinalIgnoreCase))
                {
                    Preview = JsonSerializer.Deserialize<CustomerImportPreview>(body, JsonOptions);
                    if (Preview?.PreviewId is Guid id) PreviewId = id;
                }
                else PageError = ReadApiError(body) ?? "The import request was rejected. Check the CSV and try again.";
            }
            if (!response.IsSuccessStatusCode && Preview is null && MeterPreview is null && PageError is null)
                PageError = "The import request was rejected. Check the CSV and try again.";
            if (commit && response.IsSuccessStatusCode) PageError = null;
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "The MDMS API could not process a {ImportType} CSV import.", meters ? "meter" : "customer");
            PageError = "The import service is temporarily unavailable.";
        }
        return Page();
    }

    private HttpClient CreateApiClient()
    {
        var token = User.FindFirst("mdms:access_token")?.Value;
        var client = clients.CreateClient("MdmsApi");
        if (!string.IsNullOrWhiteSpace(token)) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<IActionResult> RedirectToLoginAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToPage("/Auth/Login");
    }

    private static string? ReadApiError(string body)
    {
        try { return JsonDocument.Parse(body).RootElement.TryGetProperty("message", out var message) ? message.GetString() : null; }
        catch (JsonException) { return null; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    public sealed record CustomerImportPreview(Guid? PreviewId, int TotalRows, int ValidRows, int InvalidRows, bool Committed, IReadOnlyList<CustomerImportRow> Rows);
    public sealed record CustomerImportRow(int RowNumber, string FullName, string Email, IReadOnlyList<string> Errors);
    public sealed record MeterImportPreview(Guid? PreviewId, int TotalRows, int ValidRows, int InvalidRows, bool Committed, IReadOnlyList<MeterImportRow> Rows);
    public sealed record MeterImportRow(int RowNumber, string SerialNumber, string OwnerEmail, string Address, string TariffCategory, string InstalledOn, string Status, IReadOnlyList<string> Errors);
}
