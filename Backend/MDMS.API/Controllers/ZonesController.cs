using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/zones")]
[Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
public sealed class ZonesController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ZoneResponse>>> GetZones(CancellationToken cancellationToken)
    {
        var zones = await dbContext.Zones
            .AsNoTracking()
            .OrderBy(zone => zone.Name)
            .Select(zone => new ZoneResponse(
                zone.Id,
                zone.Code,
                zone.Name,
                zone.City,
                zone.State,
                zone.IsActive,
                zone.Meters.Count))
            .ToListAsync(cancellationToken);

        return Ok(zones);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ZoneResponse>> GetZone(Guid id, CancellationToken cancellationToken)
    {
        var zone = await dbContext.Zones
            .AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new ZoneResponse(
                item.Id,
                item.Code,
                item.Name,
                item.City,
                item.State,
                item.IsActive,
                item.Meters.Count))
            .SingleOrDefaultAsync(cancellationToken);

        return zone is null ? NotFound() : Ok(zone);
    }

    [HttpPost]
    [ProducesResponseType<ZoneResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ZoneResponse>> CreateZone(
        SaveZoneRequest request,
        CancellationToken cancellationToken)
    {
        var code = request.Code.Trim().ToUpperInvariant();
        if (await dbContext.Zones.AnyAsync(zone => zone.Code == code, cancellationToken))
        {
            return Conflict(new { message = "A zone with that code already exists." });
        }

        var zone = new Zone
        {
            Code = code,
            Name = request.Name.Trim(),
            City = request.City.Trim(),
            State = request.State.Trim(),
            IsActive = request.IsActive
        };
        dbContext.Zones.Add(zone);
        AddAuditLog("Create", zone.Id);
        await dbContext.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(GetZone), new { id = zone.Id }, ToResponse(zone, 0));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ZoneResponse>> UpdateZone(
        Guid id,
        SaveZoneRequest request,
        CancellationToken cancellationToken)
    {
        var zone = await dbContext.Zones.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (zone is null)
        {
            return NotFound();
        }

        var code = request.Code.Trim().ToUpperInvariant();
        if (await dbContext.Zones.AnyAsync(item => item.Id != id && item.Code == code, cancellationToken))
        {
            return Conflict(new { message = "A zone with that code already exists." });
        }

        zone.Code = code;
        zone.Name = request.Name.Trim();
        zone.City = request.City.Trim();
        zone.State = request.State.Trim();
        zone.IsActive = request.IsActive;
        AddAuditLog("Update", zone.Id);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Ok(ToResponse(zone, await dbContext.Meters.CountAsync(meter => meter.ZoneId == id, cancellationToken)));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeactivateZone(Guid id, CancellationToken cancellationToken)
    {
        var zone = await dbContext.Zones.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (zone is null)
        {
            return NotFound();
        }

        if (zone.IsActive)
        {
            zone.IsActive = false;
            AddAuditLog("Deactivate", zone.Id);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return NoContent();
    }

    private void AddAuditLog(string action, Guid entityId)
    {
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!),
            Action = action,
            EntityType = nameof(Zone),
            EntityId = entityId.ToString()
        });
    }

    private static ZoneResponse ToResponse(Zone zone, int meterCount) =>
        new(zone.Id, zone.Code, zone.Name, zone.City, zone.State, zone.IsActive, meterCount);
}

public sealed class SaveZoneRequest
{
    [Required, StringLength(32, MinimumLength = 2)]
    public string Code { get; init; } = "";

    [Required, StringLength(160, MinimumLength = 2)]
    public string Name { get; init; } = "";

    [Required, StringLength(120, MinimumLength = 2)]
    public string City { get; init; } = "";

    [Required, StringLength(120, MinimumLength = 2)]
    public string State { get; init; } = "";

    public bool IsActive { get; init; } = true;
}

public sealed record ZoneResponse(
    Guid Id,
    string Code,
    string Name,
    string City,
    string State,
    bool IsActive,
    int MeterCount);
