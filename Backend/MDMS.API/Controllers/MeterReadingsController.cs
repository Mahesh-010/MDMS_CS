using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/meters/{meterId:guid}/readings")]
[Authorize]
public sealed class MeterReadingsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MeterReadingResponse>>> GetReadings(
        Guid meterId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        if (from is not null && to is not null && from >= to)
        {
            return BadRequest(new { message = "The from timestamp must be earlier than the to timestamp." });
        }

        var meterQuery = ApplyUserScope(dbContext.Meters.AsNoTracking())
            .Where(meter => meter.Id == meterId);
        if (!await meterQuery.AnyAsync(cancellationToken))
        {
            return NotFound();
        }

        var query = dbContext.MeterReadings
            .AsNoTracking()
            .Where(reading => reading.MeterId == meterId);
        if (from is not null)
        {
            query = query.Where(reading => reading.ReadAtUtc >= from.Value);
        }

        if (to is not null)
        {
            query = query.Where(reading => reading.ReadAtUtc < to.Value);
        }

        var readings = await query
            .OrderByDescending(reading => reading.ReadAtUtc)
            .Take(1000)
            .Select(reading => new MeterReadingResponse(
                reading.Id,
                reading.MeterId,
                reading.ReadAtUtc,
                reading.ConsumptionKwh))
            .ToListAsync(cancellationToken);

        return Ok(readings);
    }

    private IQueryable<Meter> ApplyUserScope(IQueryable<Meter> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return query;
        }

        if (User.IsInRole(nameof(UserRole.ZoneAdmin))
            && Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId))
        {
            return query.Where(meter => meter.ZoneId == zoneId
                && dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive));
        }

        if (User.IsInRole(nameof(UserRole.EndUser))
            && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return query.Where(meter => meter.OwnerId == userId);
        }

        return query.Where(_ => false);
    }
}

public sealed record MeterReadingResponse(
    Guid Id,
    Guid MeterId,
    DateTimeOffset ReadAtUtc,
    decimal ConsumptionKwh);
