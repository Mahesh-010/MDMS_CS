using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/zone-settings")]
[Authorize(Roles = "ZoneAdmin,EnterpriseAdmin")]
public sealed class ZoneSettingsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ZoneSettingsResponse>> GetSettings(
        [FromQuery] Guid? zoneId,
        CancellationToken cancellationToken)
    {
        var resolvedZoneId = ResolveZoneId(zoneId);
        if (resolvedZoneId is null)
        {
            return User.IsInRole(nameof(UserRole.EnterpriseAdmin))
                ? BadRequest(new { message = "Select a zone to view its settings." })
                : Forbid();
        }

        var zone = await dbContext.Zones
            .AsNoTracking()
            .Where(item => item.Id == resolvedZoneId && item.IsActive)
            .Select(item => new { item.Id, item.Name })
            .SingleOrDefaultAsync(cancellationToken);
        if (zone is null)
        {
            return NotFound();
        }

        var settings = await dbContext.ZoneSettings
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.ZoneId == resolvedZoneId, cancellationToken);

        return Ok(settings is null
            ? new ZoneSettingsResponse(zone.Id, zone.Name, 450, 15, 6, 30, true, false)
            : ToResponse(zone.Name, settings));
    }

    [HttpPut]
    public async Task<ActionResult<ZoneSettingsResponse>> SaveSettings(
        SaveZoneSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var resolvedZoneId = ResolveZoneId(request.ZoneId);
        if (resolvedZoneId is null)
        {
            return User.IsInRole(nameof(UserRole.EnterpriseAdmin))
                ? BadRequest(new { message = "Select a zone before saving its settings." })
                : Forbid();
        }

        if (request.HighConsumptionKwh <= request.LowConsumptionKwh)
        {
            return BadRequest(new { message = "The high-consumption threshold must be greater than the low threshold." });
        }

        var zone = await dbContext.Zones
            .SingleOrDefaultAsync(item => item.Id == resolvedZoneId && item.IsActive, cancellationToken);
        if (zone is null)
        {
            return NotFound();
        }

        var settings = await dbContext.ZoneSettings
            .SingleOrDefaultAsync(item => item.ZoneId == resolvedZoneId, cancellationToken);
        var isNew = settings is null;
        if (settings is null)
        {
            settings = new ZoneSettings { ZoneId = resolvedZoneId.Value };
            dbContext.ZoneSettings.Add(settings);
        }

        settings.HighConsumptionKwh = request.HighConsumptionKwh;
        settings.LowConsumptionKwh = request.LowConsumptionKwh;
        settings.ReadingFrequencyHours = request.ReadingFrequencyHours;
        settings.InactiveMeterDays = request.InactiveMeterDays;
        settings.EmailNotifications = request.EmailNotifications;
        settings.SmsNotifications = request.SmsNotifications;
        settings.UpdatedAtUtc = DateTimeOffset.UtcNow;
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
            Action = isNew ? "Create" : "Update",
            EntityType = nameof(ZoneSettings),
            EntityId = settings.ZoneId.ToString()
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        return Ok(ToResponse(zone.Name, settings));
    }

    private Guid? ResolveZoneId(Guid? requestedZoneId)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return requestedZoneId;
        }

        if (!Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            || (requestedZoneId is Guid requested && requested != zoneId))
        {
            return null;
        }

        return zoneId;
    }

    private static ZoneSettingsResponse ToResponse(string zoneName, ZoneSettings settings) =>
        new(
            settings.ZoneId,
            zoneName,
            settings.HighConsumptionKwh,
            settings.LowConsumptionKwh,
            settings.ReadingFrequencyHours,
            settings.InactiveMeterDays,
            settings.EmailNotifications,
            settings.SmsNotifications);
}

public sealed record SaveZoneSettingsRequest
{
    public Guid? ZoneId { get; init; }

    [Range(1, 100000)]
    public int HighConsumptionKwh { get; init; }

    [Range(0, 100000)]
    public int LowConsumptionKwh { get; init; }

    [Range(1, 168)]
    public int ReadingFrequencyHours { get; init; }

    [Range(1, 365)]
    public int InactiveMeterDays { get; init; }

    public bool EmailNotifications { get; init; }
    public bool SmsNotifications { get; init; }
}

public sealed record ZoneSettingsResponse(
    Guid ZoneId,
    string ZoneName,
    int HighConsumptionKwh,
    int LowConsumptionKwh,
    int ReadingFrequencyHours,
    int InactiveMeterDays,
    bool EmailNotifications,
    bool SmsNotifications);
