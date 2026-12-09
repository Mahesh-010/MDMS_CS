using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Application.Common;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/alerts")]
[Authorize(Roles = "ZoneAdmin,EnterpriseAdmin")]
public sealed class AlertsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<AlertResponse>>> GetAlerts(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null,
        [FromQuery] string? severity = null,
        [FromQuery] string? status = null,
        [FromQuery] Guid? meterId = null,
        [FromQuery] string? meter = null,
        [FromQuery] Guid? zoneId = null,
        [FromQuery] string sortBy = "createdAt",
        [FromQuery] string sortDirection = "desc",
        CancellationToken cancellationToken = default)
    {
        if (!PagedQuery.Valid(page, pageSize)) return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        if (severity is not (null or "Critical" or "Warning" or "Info")) return BadRequest(new { message = "Choose Critical, Warning, or Info for severity." });
        if (status is not (null or "Open" or "Investigating" or "Resolved")) return BadRequest(new { message = "Choose Open, Investigating, or Resolved for status." });
        var query = ApplyZoneScope(dbContext.Alerts.AsNoTracking());
        if (zoneId is Guid selectedZone) query = query.Where(alert => alert.ZoneId == selectedZone || alert.Meter != null && alert.Meter.ZoneId == selectedZone);
        if (meterId is Guid selectedMeter) query = query.Where(alert => alert.MeterId == selectedMeter);
        if (!string.IsNullOrWhiteSpace(severity)) query = query.Where(alert => alert.Severity == severity);
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(alert => alert.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(meter))
        {
            var pattern = PagedQuery.ContainsPattern(meter.Trim());
            query = query.Where(alert => alert.Meter != null && EF.Functions.ILike(alert.Meter.SerialNumber, pattern, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PagedQuery.ContainsPattern(search.Trim());
            query = query.Where(alert => EF.Functions.ILike(alert.Title, pattern, "\\")
                || EF.Functions.ILike(alert.Description, pattern, "\\")
                || alert.Meter != null && (EF.Functions.ILike(alert.Meter.SerialNumber, pattern, "\\") || EF.Functions.ILike(alert.Meter.Owner.FullName, pattern, "\\")));
        }

        var sort = sortBy.ToLowerInvariant(); var direction = sortDirection.ToLowerInvariant();
        if (sort is not ("createdat" or "severity" or "status" or "meter" or "zone") || direction is not ("asc" or "desc"))
            return BadRequest(new { message = "Choose createdAt, severity, status, meter, or zone and asc or desc direction." });
        var totalCount = await query.CountAsync(cancellationToken);
        var selectedPage = PagedQuery.SelectedPage(page, pageSize, totalCount);
        var sorted = (sort, direction == "desc") switch
        {
            ("severity", false) => query.OrderBy(alert => alert.Severity),
            ("severity", true) => query.OrderByDescending(alert => alert.Severity),
            ("status", false) => query.OrderBy(alert => alert.Status),
            ("status", true) => query.OrderByDescending(alert => alert.Status),
            ("meter", false) => query.OrderBy(alert => alert.Meter == null ? "" : alert.Meter.SerialNumber),
            ("meter", true) => query.OrderByDescending(alert => alert.Meter == null ? "" : alert.Meter.SerialNumber),
            ("zone", false) => query.OrderBy(alert => alert.Zone == null ? (alert.Meter == null ? "" : alert.Meter.Zone.Name) : alert.Zone.Name),
            ("zone", true) => query.OrderByDescending(alert => alert.Zone == null ? (alert.Meter == null ? "" : alert.Meter.Zone.Name) : alert.Zone.Name),
            ("createdat", false) => query.OrderBy(alert => alert.CreatedAtUtc),
            _ => query.OrderByDescending(alert => alert.CreatedAtUtc)
        };

        var alerts = await sorted.ThenBy(alert => alert.Id).Skip((selectedPage - 1) * pageSize).Take(pageSize)
            .Select(alert => new AlertResponse(
                alert.Id,
                alert.MeterId,
                alert.Meter == null ? null : alert.Meter.SerialNumber,
                alert.Meter == null ? null : alert.Meter.Owner.FullName,
                alert.Title,
                alert.Severity,
                alert.Status,
                alert.CreatedAtUtc,
                alert.ZoneId ?? (alert.Meter == null ? null : alert.Meter.ZoneId),
                alert.Zone != null ? alert.Zone.Name : (alert.Meter == null ? null : alert.Meter.Zone.Name)))
            .ToListAsync(cancellationToken);

        return Ok(new PagedResult<AlertResponse>(alerts, selectedPage, pageSize, totalCount));
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<ActionResult<AlertResponse>> UpdateStatus(
        Guid id,
        UpdateAlertStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Status is not ("Open" or "Investigating" or "Resolved"))
        {
            return BadRequest(new { message = "Choose Open, Investigating, or Resolved for alert status." });
        }

        var alert = await ApplyZoneScope(dbContext.Alerts)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (alert is null)
        {
            return NotFound();
        }

        alert.Status = request.Status;
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!),
            Action = "UpdateStatus",
            EntityType = nameof(MeterAlert),
            EntityId = alert.Id.ToString()
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        var result = await ApplyZoneScope(dbContext.Alerts.AsNoTracking())
            .Where(item => item.Id == alert.Id)
            .Select(item => new AlertResponse(
                item.Id,
                item.MeterId,
                item.Meter == null ? null : item.Meter.SerialNumber,
                item.Meter == null ? null : item.Meter.Owner.FullName,
                item.Title,
                item.Severity,
                item.Status,
                item.CreatedAtUtc,
                item.ZoneId ?? (item.Meter == null ? null : item.Meter.ZoneId),
                item.Zone != null ? item.Zone.Name : (item.Meter == null ? null : item.Meter.Zone.Name)))
            .SingleAsync(cancellationToken);

        return Ok(result);
    }

    private IQueryable<MeterAlert> ApplyZoneScope(IQueryable<MeterAlert> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return query;
        }

        return Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            ? query.Where(alert => (alert.ZoneId == zoneId || alert.Meter != null && alert.Meter.ZoneId == zoneId)
                && dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive))
            : query.Where(_ => false);
    }
}

public sealed class UpdateAlertStatusRequest
{
    [Required, StringLength(32)]
    public string Status { get; init; } = "";
}

public sealed record AlertResponse(
    Guid Id,
    Guid? MeterId,
    string? MeterSerialNumber,
    string? CustomerName,
    string Title,
    string Severity,
    string Status,
    DateTimeOffset CreatedAtUtc,
    Guid? ZoneId,
    string? ZoneName);
