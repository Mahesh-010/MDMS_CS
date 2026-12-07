using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MDMS.API.Services;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

namespace MDMS.API.Services.Imports;

public sealed class CustomerCsvImportService(
    MdmsDbContext db,
    CustomerCsvImportValidator validator,
    IPasswordResetService passwordResetService,
    UserManager<AppUser> userManager)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ImportOperationResult<CustomerImportPreview>> ProcessAsync(
        string content, string fileName, Guid actorId, Guid zoneId, bool commit, Guid? previewId, CancellationToken ct)
    {
        var hash = Hash(content);
        if (!commit)
        {
            IReadOnlyList<CustomerImportRow> previewRows;
            try { previewRows = await validator.ValidateAsync(content, ct); }
            catch (FormatException ex) { return new(400, null, ex.Message); }
            var previewInvalid = previewRows.Count(row => row.Errors.Count > 0);
            var job = CreateJob(actorId, zoneId, "Customers", fileName, previewRows.Count, previewRows.Count - previewInvalid, previewInvalid, hash, previewRows);
            db.ImportJobs.Add(job);
            await db.SaveChangesAsync(ct);
            return new(200, new CustomerImportPreview(job.Id, previewRows.Count, previewRows.Count - previewInvalid, previewInvalid, false, previewRows));
        }
        if (previewId is not Guid selectedId) return new(400, null, "Preview the same CSV before committing it.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var jobToCommit = await db.ImportJobs.SingleOrDefaultAsync(job => job.Id == selectedId
            && job.UserId == actorId && job.ZoneId == zoneId && job.EntityType == "Customers" && job.Status == "Previewed", ct);
        if (jobToCommit is null || jobToCommit.Summary != $"sha256:{hash}")
            return new(400, null, "This preview is missing, expired, or belongs to a different CSV. Preview the file again.");
        IReadOnlyList<CustomerImportRow> rows;
        try { rows = await validator.ValidateAsync(content, ct); }
        catch (FormatException ex) { return new(400, null, ex.Message); }
        var invalid = rows.Count(row => row.Errors.Count > 0);
        if (invalid > 0)
        {
            jobToCommit.ValidRows = rows.Count - invalid; jobToCommit.ErrorRows = invalid; jobToCommit.RowResultsJson = JsonSerializer.Serialize(rows, JsonOptions);
            await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
            return new(400, new CustomerImportPreview(jobToCommit.Id, rows.Count, rows.Count - invalid, invalid, false, rows));
        }

        var created = new List<AppUser>(rows.Count);
        foreach (var row in rows)
        {
            var user = new AppUser { FullName = row.FullName, Email = row.Email, UserName = row.Email, Role = UserRole.EndUser, ZoneId = zoneId, IsSetupPending = true };
            var generatedPassword = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(48));
            var createResult = await userManager.CreateAsync(user, generatedPassword);
            if (!createResult.Succeeded)
                throw new InvalidOperationException("Identity could not create an imported customer account.");
            var roleResult = await userManager.AddToRoleAsync(user, UserRole.EndUser.ToString());
            if (!roleResult.Succeeded)
                throw new InvalidOperationException("Identity could not assign the imported customer role.");
            created.Add(user);
            db.AuditLogs.Add(new AuditLog { UserId = actorId, ZoneId = zoneId, Action = "ImportCreate", EntityType = nameof(AppUser), EntityId = user.Id.ToString(), Outcome = "Success", Details = "Customer created through validated CSV import." });
        }
        jobToCommit.Status = "Completed"; jobToCommit.ImportedRows = created.Count; jobToCommit.ValidRows = created.Count; jobToCommit.ErrorRows = 0;
        jobToCommit.RowResultsJson = JsonSerializer.Serialize(rows, JsonOptions);
        jobToCommit.Summary = $"sha256:{hash}; imported {created.Count} customers.";
        AddCommitAudit(actorId, zoneId, jobToCommit.Id, created.Count);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        foreach (var user in created) await passwordResetService.SendAccountSetupAsync(user.Id, ct);
        return new(200, new CustomerImportPreview(jobToCommit.Id, rows.Count, rows.Count, 0, true, rows));
    }

    internal static ImportJob CreateJob<T>(Guid actorId, Guid zoneId, string type, string fileName, int total, int valid, int errors, string hash, IReadOnlyList<T> rows) => new()
    {
        UserId = actorId, ZoneId = zoneId, EntityType = type, FileName = Path.GetFileName(fileName),
        TotalRows = total, ValidRows = valid, ErrorRows = errors, Status = "Previewed", Summary = $"sha256:{hash}",
        RowResultsJson = JsonSerializer.Serialize(rows, JsonOptions)
    };

    internal static string Hash(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    internal static void AddCommitAudit(MdmsDbContext db, Guid actorId, Guid zoneId, Guid jobId, string entityType, int rows) =>
        db.AuditLogs.Add(new AuditLog
        {
            UserId = actorId, ZoneId = zoneId, Action = "ImportCommit", EntityType = entityType,
            EntityId = jobId.ToString(), Outcome = "Success", Details = $"Imported {rows} rows through CSV import."
        });

    private void AddCommitAudit(Guid actorId, Guid zoneId, Guid jobId, int rows) =>
        AddCommitAudit(db, actorId, zoneId, jobId, nameof(AppUser), rows);
}
