using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Data;
using MDMS.API.Services;
using MDMS.Application.Authentication;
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
    IPasswordHashService passwordHashService,
    IPasswordResetService passwordResetService) : ControllerBase
{
    [HttpPost("customers/preview")]
    [RequestSizeLimit(2_097_152)]
    [ProducesResponseType<CustomerImportPreview>(StatusCodes.Status200OK)]
    [ProducesResponseType<CustomerImportPreview>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CustomerImportPreview>> PreviewCustomers(
        [FromForm] IFormFile file, [FromQuery] bool commit = false, [FromQuery] Guid? previewId = null, CancellationToken ct = default)
    {
        if (!Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            || !await db.Zones.AnyAsync(zone => zone.Id == zoneId && zone.IsActive, ct)) return Forbid();
        if (file is null || file.Length == 0 || file.Length > 2_097_152)
            return BadRequest(new { message = "Upload a non-empty CSV file no larger than 2 MB." });

        string content;
        using (var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, true))
            content = await reader.ReadToEndAsync(ct);
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Unauthorized();
        var contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        var lines = content.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2 || lines.Length > 1001)
            return BadRequest(new { message = "The CSV needs a header and 1 to 1000 customer rows." });
        if (!TryParseCsvLine(lines[0], out var headers))
            return BadRequest(new { message = "The CSV header is malformed." });
        var nameColumn = headers.FindIndex(value => value.Equals("FullName", StringComparison.OrdinalIgnoreCase));
        var emailColumn = headers.FindIndex(value => value.Equals("Email", StringComparison.OrdinalIgnoreCase));
        if (nameColumn < 0 || emailColumn < 0 || nameColumn == emailColumn)
            return BadRequest(new { message = "Include distinct FullName and Email columns in the header." });

        var rows = new List<CustomerImportRow>(lines.Length - 1);
        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 1; index < lines.Length; index++)
        {
            var errors = new List<string>();
            if (!TryParseCsvLine(lines[index], out var columns) || columns.Count <= Math.Max(nameColumn, emailColumn))
            {
                rows.Add(new CustomerImportRow(index + 1, "", "", ["The row is malformed or has missing columns." ]));
                continue;
            }
            var fullName = columns[nameColumn].Trim();
            var email = columns[emailColumn].Trim().ToLowerInvariant();
            if (fullName.Length is < 2 or > 160) errors.Add("FullName must contain 2 to 160 characters.");
            if (email.Length > 320 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email)) errors.Add("Email must be a valid address of at most 320 characters.");
            if (email.Length > 0 && !seenEmails.Add(email)) errors.Add("Email is duplicated in this file.");
            rows.Add(new CustomerImportRow(index + 1, fullName, email, errors));
        }

        var candidateEmails = rows.Where(row => row.Errors.Count == 0).Select(row => row.Email).Distinct().ToArray();
        var existingEmails = (await db.Users.AsNoTracking().Where(user => candidateEmails.Contains(user.Email))
            .Select(user => user.Email).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        rows = rows.Select(row => existingEmails.Contains(row.Email)
            ? row with { Errors = row.Errors.Append("An account with this email already exists.").ToArray() }
            : row).ToList();
        var invalidCount = rows.Count(row => row.Errors.Count > 0);
        if (!commit)
        {
            var preview = new ImportJob
            {
                UserId = actorId,
                ZoneId = zoneId,
                EntityType = "Customers",
                FileName = Path.GetFileName(file.FileName),
                TotalRows = rows.Count,
                ValidRows = rows.Count - invalidCount,
                ErrorRows = invalidCount,
                Status = "Previewed",
                Summary = $"sha256:{contentHash}"
            };
            db.ImportJobs.Add(preview);
            await db.SaveChangesAsync(ct);
            return Ok(new CustomerImportPreview(preview.Id, rows.Count, rows.Count - invalidCount, invalidCount, false, rows));
        }
        if (previewId is not Guid selectedPreviewId) return BadRequest(new { message = "Preview the same CSV before committing it." });
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var importJob = await db.ImportJobs.SingleOrDefaultAsync(job => job.Id == selectedPreviewId
            && job.UserId == actorId && job.ZoneId == zoneId && job.EntityType == "Customers" && job.Status == "Previewed", ct);
        if (importJob is null || !string.Equals(importJob.Summary, $"sha256:{contentHash}", StringComparison.Ordinal))
            return BadRequest(new { message = "This preview is missing, expired, or belongs to a different CSV. Preview the file again." });
        if (invalidCount > 0)
            return BadRequest(new CustomerImportPreview(importJob.Id, rows.Count, rows.Count - invalidCount, invalidCount, false, rows));

        var newUsers = new List<AppUser>(rows.Count);
        foreach (var row in rows)
        {
            var user = new AppUser { FullName = row.FullName, Email = row.Email, Role = UserRole.EndUser, ZoneId = zoneId, IsSetupPending = true };
            var temporaryPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
            user.PasswordHash = passwordHashService.HashPassword(user, temporaryPassword);
            db.Users.Add(user);
            newUsers.Add(user);
            db.AuditLogs.Add(new AuditLog { UserId = actorId, ZoneId = zoneId, Action = "ImportCreate", EntityType = nameof(AppUser), EntityId = user.Id.ToString(), Outcome = "Success", Details = "Customer created through validated CSV import." });
        }
        importJob.Status = "Completed";
        importJob.ImportedRows = newUsers.Count;
        importJob.ValidRows = newUsers.Count;
        importJob.Summary = $"sha256:{contentHash}; imported {newUsers.Count} customers.";
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        foreach (var user in newUsers) await passwordResetService.SendAccountSetupAsync(user.Id, ct);
        return Ok(new CustomerImportPreview(importJob.Id, rows.Count, rows.Count, 0, true, rows));
    }

    private static bool TryParseCsvLine(string line, out List<string> values)
    {
        values = [];
        var value = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (character == '"')
            {
                if (quoted && index + 1 < line.Length && line[index + 1] == '"') { value.Append('"'); index++; }
                else quoted = !quoted;
            }
            else if (character == ',' && !quoted) { values.Add(value.ToString()); value.Clear(); }
            else value.Append(character);
        }
        if (quoted) return false;
        values.Add(value.ToString());
        return true;
    }
}

public sealed record CustomerImportRow(int RowNumber, string FullName, string Email, IReadOnlyList<string> Errors);
public sealed record CustomerImportPreview(Guid? PreviewId, int TotalRows, int ValidRows, int InvalidRows, bool Committed, IReadOnlyList<CustomerImportRow> Rows);
