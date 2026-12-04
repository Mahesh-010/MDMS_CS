using System.Data;
using System.Globalization;
using System.Text.Json;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Services.Imports;

public sealed class MeterCsvImportService(MdmsDbContext db, MeterCsvImportValidator validator)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<ImportOperationResult<MeterImportPreview>> ProcessAsync(
        string content, string fileName, Guid actorId, Guid zoneId, bool commit, Guid? previewId, CancellationToken ct)
    {
        var hash = CustomerCsvImportService.Hash(content);
        if (!commit)
        {
            IReadOnlyList<MeterImportRow> previewRows;
            try { previewRows = await validator.ValidateAsync(content, zoneId, ct); }
            catch (FormatException ex) { return new(400, null, ex.Message); }
            catch (InvalidOperationException ex) { return new(403, null, ex.Message); }
            var previewInvalid = previewRows.Count(row => row.Errors.Count > 0);
            var job = CustomerCsvImportService.CreateJob(actorId, zoneId, "Meters", fileName, previewRows.Count, previewRows.Count - previewInvalid, previewInvalid, hash, previewRows);
            db.ImportJobs.Add(job); await db.SaveChangesAsync(ct);
            return new(200, new MeterImportPreview(job.Id, previewRows.Count, previewRows.Count - previewInvalid, previewInvalid, false, previewRows));
        }
        if (previewId is not Guid selectedId) return new(400, null, "Preview the same CSV before committing it.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var jobToCommit = await db.ImportJobs.SingleOrDefaultAsync(job => job.Id == selectedId
            && job.UserId == actorId && job.ZoneId == zoneId && job.EntityType == "Meters" && job.Status == "Previewed", ct);
        if (jobToCommit is null || jobToCommit.Summary != $"sha256:{hash}")
            return new(400, null, "This preview is missing, expired, or belongs to a different CSV. Preview the file again.");
        IReadOnlyList<MeterImportRow> rows;
        try { rows = await validator.ValidateAsync(content, zoneId, ct); }
        catch (FormatException ex) { return new(400, null, ex.Message); }
        catch (InvalidOperationException ex) { return new(403, null, ex.Message); }
        var invalid = rows.Count(row => row.Errors.Count > 0);
        if (invalid > 0)
        {
            jobToCommit.ValidRows = rows.Count - invalid; jobToCommit.ErrorRows = invalid; jobToCommit.RowResultsJson = JsonSerializer.Serialize(rows, JsonOptions);
            await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
            return new(400, new MeterImportPreview(jobToCommit.Id, rows.Count, rows.Count - invalid, invalid, false, rows));
        }

        var ownerEmails = rows.Select(row => row.OwnerEmail).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var owners = await db.Users.Where(user => ownerEmails.Contains(user.Email.ToLower())
                && user.IsActive && user.Role == UserRole.EndUser && user.ZoneId == zoneId)
            .ToDictionaryAsync(user => user.Email.ToLower(), StringComparer.OrdinalIgnoreCase, ct);
        foreach (var row in rows)
        {
            if (!DateOnly.TryParse(row.InstalledOn, CultureInfo.InvariantCulture, DateTimeStyles.None, out var installedOn)
                || !owners.TryGetValue(row.OwnerEmail, out var owner))
                return new(400, null, "The CSV became invalid while committing. Preview it again.");
            db.Meters.Add(new Meter
            {
                SerialNumber = row.SerialNumber.ToUpperInvariant(), OwnerId = owner.Id, ZoneId = zoneId,
                Address = row.Address, TariffCategory = MeterCsvImportValidator.CanonicalTariff(row.TariffCategory),
                InstalledOn = installedOn, Status = MeterCsvImportValidator.CanonicalStatus(row.Status)
            });
        }
        jobToCommit.Status = "Completed"; jobToCommit.ImportedRows = rows.Count; jobToCommit.ValidRows = rows.Count; jobToCommit.ErrorRows = 0;
        jobToCommit.RowResultsJson = JsonSerializer.Serialize(rows, JsonOptions);
        jobToCommit.Summary = $"sha256:{hash}; imported {rows.Count} meters.";
        CustomerCsvImportService.AddCommitAudit(db, actorId, zoneId, jobToCommit.Id, nameof(Meter), rows.Count);
        await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
        return new(200, new MeterImportPreview(jobToCommit.Id, rows.Count, rows.Count, 0, true, rows));
    }
}
