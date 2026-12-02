using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Domain.Entities;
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
    public async Task<ActionResult<IReadOnlyList<AlertResponse>>> GetAlerts(
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var query = ApplyZoneScope(dbContext.Alerts.AsNoTracking());
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(alert => alert.Status == status);
        }

        var alerts = await query
            .OrderByDescending(alert => alert.CreatedAtUtc)
            .Select(alert => new AlertResponse(
                alert.Id,
                alert.MeterId,
                alert.Meter == null ? null : alert.Meter.SerialNumber,
                alert.Meter == null ? null : alert.Meter.Owner.FullName,
                alert.Title,
                alert.Severity,
                alert.Status,
                alert.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(alerts);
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
                item.CreatedAtUtc))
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
            ? query.Where(alert => alert.Meter != null
                && alert.Meter.ZoneId == zoneId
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
    DateTimeOffset CreatedAtUtc);
