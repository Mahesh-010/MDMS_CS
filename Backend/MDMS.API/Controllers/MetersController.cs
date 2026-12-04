using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/meters")]
[Authorize(Roles = "ZoneAdmin,EnterpriseAdmin")]
public sealed class MetersController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MeterResponse>>> GetMeters(
        [FromQuery] string? search,
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var query = ApplyZoneScope(dbContext.Meters.AsNoTracking());
        if (!string.IsNullOrWhiteSpace(status)
            && status is not ("Active" or "Pending" or "Deactivated"))
        {
            return BadRequest(new { message = "Choose Active, Pending, or Deactivated for meter status." });
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            query = query.Where(meter =>
                meter.SerialNumber.Contains(value)
                || meter.Owner.FullName.Contains(value)
                || meter.Address.Contains(value));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(meter => meter.Status == status);
        }

        var meters = await query
            .OrderBy(meter => meter.SerialNumber)
            .Select(meter => new MeterResponse(
                meter.Id,
                meter.SerialNumber,
                meter.OwnerId,
                meter.Owner.FullName,
                meter.ZoneId,
                meter.Zone.Name,
                meter.Address,
                meter.Status,
                meter.InstalledOn,
                meter.Readings.OrderByDescending(reading => reading.ReadAtUtc)
                    .Select(reading => (DateTimeOffset?)reading.ReadAtUtc)
                    .FirstOrDefault(),
                meter.Readings.OrderByDescending(reading => reading.ReadAtUtc)
                    .Select(reading => (decimal?)reading.ConsumptionKwh)
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);

        return Ok(meters);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<MeterResponse>> GetMeter(Guid id, CancellationToken cancellationToken)
    {
        var meter = await ApplyZoneScope(dbContext.Meters.AsNoTracking())
            .Where(item => item.Id == id)
            .Select(item => new MeterResponse(
                item.Id,
                item.SerialNumber,
                item.OwnerId,
                item.Owner.FullName,
                item.ZoneId,
                item.Zone.Name,
                item.Address,
                item.Status,
                item.InstalledOn,
                item.Readings.OrderByDescending(reading => reading.ReadAtUtc)
                    .Select(reading => (DateTimeOffset?)reading.ReadAtUtc)
                    .FirstOrDefault(),
                item.Readings.OrderByDescending(reading => reading.ReadAtUtc)
                    .Select(reading => (decimal?)reading.ConsumptionKwh)
                    .FirstOrDefault()))
            .SingleOrDefaultAsync(cancellationToken);

        return meter is null ? NotFound() : Ok(meter);
    }

    [HttpPost]
    [ProducesResponseType<MeterResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<MeterResponse>> CreateMeter(
        CreateMeterRequest request,
        CancellationToken cancellationToken)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)) && request.ZoneId is null)
        {
            return BadRequest(new { message = "A zone is required for a meter." });
        }

        var zoneId = ResolveZoneId(request.ZoneId);
        if (zoneId is null)
        {
            return Forbid();
        }

        var zoneExists = await dbContext.Zones.AnyAsync(
            zone => zone.Id == zoneId && zone.IsActive,
            cancellationToken);
        if (!zoneExists)
        {
            return BadRequest(new { message = "The selected zone does not exist or is inactive." });
        }

        var owner = await dbContext.Users.SingleOrDefaultAsync(
            user => user.Id == request.OwnerId && user.IsActive && user.Role == UserRole.EndUser,
            cancellationToken);
        if (owner is null || (owner.ZoneId is Guid ownerZoneId && ownerZoneId != zoneId))
        {
            return BadRequest(new { message = "Select an active End-user account in the meter's zone." });
        }

        var serialNumber = request.SerialNumber.Trim().ToUpperInvariant();
        if (await dbContext.Meters.AnyAsync(meter => meter.SerialNumber == serialNumber, cancellationToken))
        {
            return Conflict(new { message = "A meter with that serial number already exists." });
        }

        if (request.InstalledOn == default || request.InstalledOn > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return BadRequest(new { message = "The installation date must be a valid date no later than today." });
        }

        if (!IsValidStatus(request.Status))
        {
            return BadRequest(new { message = "Choose Active, Pending, or Deactivated for meter status." });
        }

        var meter = new Meter
        {
            SerialNumber = serialNumber,
            OwnerId = owner.Id,
            ZoneId = zoneId.Value,
            Address = request.Address.Trim(),
            Status = request.Status,
            InstalledOn = request.InstalledOn
        };
        dbContext.Meters.Add(meter);
        AddAuditLog("Create", meter.Id);
        await dbContext.SaveChangesAsync(cancellationToken);

        var result = await ToResponseAsync(meter.Id, cancellationToken);
        return CreatedAtAction(nameof(GetMeter), new { id = meter.Id }, result);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<MeterResponse>> UpdateMeter(
        Guid id,
        UpdateMeterRequest request,
        CancellationToken cancellationToken)
    {
        var meter = await ApplyZoneScope(dbContext.Meters)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (meter is null)
        {
            return NotFound();
        }

        if (!IsValidStatus(request.Status))
        {
            return BadRequest(new { message = "Choose Active, Pending, or Deactivated for meter status." });
        }

        meter.Address = request.Address.Trim();
        meter.Status = request.Status;
        AddAuditLog("Update", meter.Id);
        await dbContext.SaveChangesAsync(cancellationToken);

        return Ok(await ToResponseAsync(meter.Id, cancellationToken));
    }

    [HttpPatch("{id:guid}/status")]
    [ProducesResponseType<MeterResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MeterResponse>> UpdateMeterStatus(
        Guid id,
        UpdateMeterStatusRequest request,
        CancellationToken cancellationToken)
    {
        var meter = await ApplyZoneScope(dbContext.Meters)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (meter is null)
        {
            return NotFound();
        }

        if (!IsValidStatus(request.Status))
        {
            return BadRequest(new { message = "Choose Active, Pending, or Deactivated for meter status." });
        }

        if (meter.Status != request.Status)
        {
            meter.Status = request.Status;
            AddAuditLog("UpdateStatus", meter.Id);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return Ok(await ToResponseAsync(meter.Id, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeactivateMeter(Guid id, CancellationToken cancellationToken)
    {
        var meter = await ApplyZoneScope(dbContext.Meters)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (meter is null)
        {
            return NotFound();
        }

        if (meter.Status != "Deactivated")
        {
            meter.Status = "Deactivated";
            AddAuditLog("Deactivate", meter.Id);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return NoContent();
    }

    private IQueryable<Meter> ApplyZoneScope(IQueryable<Meter> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return query;
        }

        return Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            ? query.Where(meter => meter.ZoneId == zoneId
                && dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive))
            : query.Where(_ => false);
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

    private void AddAuditLog(string action, Guid entityId)
    {
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!),
            Action = action,
            EntityType = nameof(Meter),
            EntityId = entityId.ToString()
        });
    }

    private async Task<MeterResponse> ToResponseAsync(Guid id, CancellationToken cancellationToken) =>
        await ApplyZoneScope(dbContext.Meters.AsNoTracking())
            .Where(meter => meter.Id == id)
            .Select(meter => new MeterResponse(
                meter.Id,
                meter.SerialNumber,
                meter.OwnerId,
                meter.Owner.FullName,
                meter.ZoneId,
                meter.Zone.Name,
                meter.Address,
                meter.Status,
                meter.InstalledOn,
                meter.Readings.OrderByDescending(reading => reading.ReadAtUtc)
                    .Select(reading => (DateTimeOffset?)reading.ReadAtUtc)
                    .FirstOrDefault(),
                meter.Readings.OrderByDescending(reading => reading.ReadAtUtc)
                    .Select(reading => (decimal?)reading.ConsumptionKwh)
                    .FirstOrDefault()))
            .SingleAsync(cancellationToken);

    private static bool IsValidStatus(string status) =>
        status is "Active" or "Pending" or "Deactivated";
}

public sealed class CreateMeterRequest
{
    [Required, StringLength(64, MinimumLength = 2)]
    public string SerialNumber { get; init; } = "";

    [Required]
    public Guid OwnerId { get; init; }

    public Guid? ZoneId { get; init; }

    [Required, StringLength(320, MinimumLength = 5)]
    public string Address { get; init; } = "";

    [Required]
    public DateOnly InstalledOn { get; init; }

    [Required, StringLength(32)]
    public string Status { get; init; } = "Active";
}

public sealed class UpdateMeterRequest
{
    [Required, StringLength(320, MinimumLength = 5)]
    public string Address { get; init; } = "";

    [Required, StringLength(32)]
    public string Status { get; init; } = "";
}

/// <summary>Changes only the operational status of a meter.</summary>
public sealed record UpdateMeterStatusRequest
{
    /// <summary>One of Active, Pending, or Deactivated.</summary>
    [Required, StringLength(32)]
    public string Status { get; init; } = "";
}

/// <summary>Represents a meter and its latest recorded reading.</summary>
public sealed record MeterResponse(
    Guid Id,
    string SerialNumber,
    Guid OwnerId,
    string OwnerName,
    Guid ZoneId,
    string ZoneName,
    string Address,
    string Status,
    DateOnly InstalledOn,
    DateTimeOffset? LastReadAtUtc,
    decimal? LatestConsumptionKwh);
