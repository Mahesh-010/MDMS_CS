using System.Net;
using System.Net.Http.Headers;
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
    public CustomerImportPreview? Preview { get; private set; }
    public string? PageError { get; private set; }

    public Task<IActionResult> OnPostPreviewAsync(CancellationToken ct) => SubmitAsync(false, ct);
    public Task<IActionResult> OnPostCommitAsync(CancellationToken ct) => SubmitAsync(true, ct);

    private async Task<IActionResult> SubmitAsync(bool commit, CancellationToken ct)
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

        using var client = clients.CreateClient("MdmsApi");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", User.FindFirst("mdms:access_token")?.Value);
        using var form = new MultipartFormDataContent();
        await using var stream = Upload.OpenReadStream();
        using var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", Path.GetFileName(Upload.FileName));
        var route = "api/imports/customers/preview" + (commit ? $"?commit=true&previewId={PreviewId:D}" : "");
        try
        {
            using var response = await client.PostAsync(route, form, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return RedirectToPage("/Auth/Login");
            }
            if (response.Content.Headers.ContentType?.MediaType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                if (response.IsSuccessStatusCode || body.Contains("PreviewId", StringComparison.OrdinalIgnoreCase))
                {
                    Preview = JsonSerializer.Deserialize<CustomerImportPreview>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                    if (Preview?.PreviewId is Guid id) PreviewId = id;
                }
                else
                {
                    try { Preview = JsonSerializer.Deserialize<CustomerImportPreview>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
                    catch (JsonException) { }
                    if (Preview is null) PageError = "The import request was rejected. Check the CSV format and try again.";
                }
            }
            if (!response.IsSuccessStatusCode && Preview is null) PageError = "The import request was rejected. Check the CSV format and try again.";
            if (commit && response.IsSuccessStatusCode) PageError = null;
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "The MDMS API could not process a customer CSV import.");
            PageError = "The import service is temporarily unavailable.";
        }
        return Page();
    }

    public sealed record CustomerImportPreview(Guid? PreviewId, int TotalRows, int ValidRows, int InvalidRows, bool Committed, IReadOnlyList<CustomerImportRow> Rows);
    public sealed record CustomerImportRow(int RowNumber, string FullName, string Email, IReadOnlyList<string> Errors);
}
