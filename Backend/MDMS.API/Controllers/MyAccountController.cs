using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/me")]
[Authorize(Roles = nameof(UserRole.EndUser))]
public sealed class MyAccountController(MdmsDbContext db) : ControllerBase
{
    [HttpGet("meters")]
    public async Task<ActionResult<IReadOnlyList<MyMeterResponse>>> GetMyMeters(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Unauthorized();
        var meters = await db.Meters.AsNoTracking()
            .Where(meter => meter.OwnerId == userId)
            .OrderBy(meter => meter.SerialNumber)
            .Select(meter => new MyMeterResponse(
                meter.Id,
                meter.SerialNumber,
                meter.Status,
                meter.Zone.Name,
                meter.Readings.OrderByDescending(reading => reading.ReadAtUtc)
                    .Select(reading => (DateTimeOffset?)reading.ReadAtUtc).FirstOrDefault(),
                meter.Readings.OrderByDescending(reading => reading.ReadAtUtc)
                    .Select(reading => (decimal?)reading.ConsumptionKwh).FirstOrDefault()))
            .ToListAsync(ct);
        return Ok(meters);
    }
}

public sealed record MyMeterResponse(
    Guid Id,
    string SerialNumber,
    string Status,
    string ZoneName,
    DateTimeOffset? LastSyncedAtUtc,
    decimal? LatestConsumptionKwh);
