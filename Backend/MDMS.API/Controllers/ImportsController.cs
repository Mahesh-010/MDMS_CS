using System.Security.Claims;
using System.Text;
using System.Text.Json;
using MDMS.API.Services.Imports;
using MDMS.Application.Common;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/imports")]
[Authorize(Roles = nameof(UserRole.ZoneAdmin))]
public sealed class ImportsController(
    MdmsDbContext db,
    CustomerCsvImportService customerImports,
    MeterCsvImportService meterImports) : ControllerBase
{
    private const long MaxFileBytes = 2_097_152;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [HttpPost("customers/preview")]
    [RequestSizeLimit(MaxFileBytes)]
    [ProducesResponseType<CustomerImportPreview>(StatusCodes.Status200OK)]
    [ProducesResponseType<CustomerImportPreview>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CustomerImportPreview>> PreviewCustomers(
        [FromForm] IFormFile? file, [FromQuery] bool commit = false, [FromQuery] Guid? previewId = null, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        if (!scope.IsValid) return Forbid();
        if (!IsValidFile(file)) return BadRequest(new { message = "Upload a non-empty CSV file no larger than 2 MB." });
        var content = await ReadContentAsync(file!, ct);
        var result = await customerImports.ProcessAsync(content, file!.FileName, scope.ActorId, scope.ZoneId, commit, previewId, ct);
        return ToActionResult(result);
    }

    [HttpPost("meters/preview")]
    [RequestSizeLimit(MaxFileBytes)]
    [ProducesResponseType<MeterImportPreview>(StatusCodes.Status200OK)]
    [ProducesResponseType<MeterImportPreview>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<MeterImportPreview>> PreviewMeters(
        [FromForm] IFormFile? file, [FromQuery] bool commit = false, [FromQuery] Guid? previewId = null, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        if (!scope.IsValid) return Forbid();
        if (!IsValidFile(file)) return BadRequest(new { message = "Upload a non-empty CSV file no larger than 2 MB." });
        var content = await ReadContentAsync(file!, ct);
        var result = await meterImports.ProcessAsync(content, file!.FileName, scope.ActorId, scope.ZoneId, commit, previewId, ct);
        return ToActionResult(result);
    }

    [HttpGet("{previewId:guid}/errors.csv")]
    public async Task<IActionResult> DownloadErrors(Guid previewId, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            || !Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Forbid();
        var job = await db.ImportJobs.AsNoTracking().SingleOrDefaultAsync(item => item.Id == previewId
            && item.UserId == actorId && item.ZoneId == zoneId, ct);
        if (job is null) return NotFound();
        var csv = new StringBuilder();
        if (job.EntityType == "Meters")
        {
            csv.Append(CsvWriter.Row("rowNumber", "serialNumber", "ownerEmail", "address", "tariffCategory", "installedOn", "status", "errors")).Append("\r\n");
            foreach (var row in JsonSerializer.Deserialize<List<MeterImportRow>>(job.RowResultsJson, JsonOptions) ?? [])
                if (row.Errors.Count > 0) csv.Append(CsvWriter.Row(row.RowNumber.ToString(), row.SerialNumber, row.OwnerEmail, row.Address, row.TariffCategory, row.InstalledOn, row.Status, string.Join("; ", row.Errors))).Append("\r\n");
        }
        else if (job.EntityType == "Customers")
        {
            csv.Append(CsvWriter.Row("rowNumber", "fullName", "email", "errors")).Append("\r\n");
            foreach (var row in JsonSerializer.Deserialize<List<CustomerImportRow>>(job.RowResultsJson, JsonOptions) ?? [])
                if (row.Errors.Count > 0) csv.Append(CsvWriter.Row(row.RowNumber.ToString(), row.FullName, row.Email, string.Join("; ", row.Errors))).Append("\r\n");
        }
        else return BadRequest(new { message = "This import type has no downloadable row error report." });

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"import-errors-{previewId:N}.csv");
    }

    private async Task<(bool IsValid, Guid ActorId, Guid ZoneId)> GetScopeAsync(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)
            || !Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)) return (false, Guid.Empty, Guid.Empty);
        var valid = await db.Zones.AnyAsync(zone => zone.Id == zoneId && zone.IsActive, ct);
        return (valid, actorId, zoneId);
    }

    private static bool IsValidFile(IFormFile? file) => file is { Length: > 0 } && file.Length <= MaxFileBytes;

    private static async Task<string> ReadContentAsync(IFormFile file, CancellationToken ct)
    {
        using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, true);
        return await reader.ReadToEndAsync(ct);
    }

    private ActionResult<T> ToActionResult<T>(ImportOperationResult<T> result)
    {
        if (result.Body is not null) return StatusCode(result.StatusCode, result.Body);
        return StatusCode(result.StatusCode, new { message = result.Message ?? "The import could not be processed." });
    }
}
