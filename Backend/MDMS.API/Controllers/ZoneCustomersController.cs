using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/zone-customers")]
[Authorize(Roles = "ZoneAdmin,EnterpriseAdmin")]
public sealed class ZoneCustomersController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ZoneCustomerResponse>>> GetCustomers(
        [FromQuery] Guid? zoneId,
        CancellationToken cancellationToken)
    {
        Guid? scopedZoneId = zoneId;
        var query = dbContext.Users
            .AsNoTracking()
            .Where(user => user.Role == UserRole.EndUser);

        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            if (zoneId is Guid requestedZoneId)
            {
                query = query.Where(user => user.ZoneId == requestedZoneId
                    || user.Meters.Any(meter => meter.ZoneId == requestedZoneId));
            }
        }
        else if (Guid.TryParse(User.FindFirstValue("zone_id"), out var assignedZoneId))
        {
            scopedZoneId = assignedZoneId;
            query = query.Where(user =>
                (user.ZoneId == assignedZoneId || user.Meters.Any(meter => meter.ZoneId == assignedZoneId))
                && dbContext.Zones.Any(zone => zone.Id == assignedZoneId && zone.IsActive));
        }
        else
        {
            return Forbid();
        }

        var customers = await query
            .OrderBy(user => user.FullName)
            .Select(user => new ZoneCustomerResponse(
                user.Id,
                user.FullName,
                user.Email,
                user.IsActive,
                user.ZoneId,
                user.Meters
                    .Where(meter => scopedZoneId == null || meter.ZoneId == scopedZoneId)
                    .Select(meter => meter.Zone.Name)
                    .FirstOrDefault() ?? (user.Zone == null ? null : user.Zone.Name),
                scopedZoneId == null
                    ? user.Meters.Count
                    : user.Meters.Count(meter => meter.ZoneId == scopedZoneId)))
            .ToListAsync(cancellationToken);

        return Ok(customers);
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<ActionResult<ZoneCustomerResponse>> UpdateCustomerStatus(
        Guid id,
        UpdateZoneCustomerStatusRequest request,
        CancellationToken cancellationToken)
    {
        var customerQuery = dbContext.Users.Where(user => user.Id == id && user.Role == UserRole.EndUser);
        Guid? scopedZoneId = null;
        if (!User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            if (!Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId))
            {
                return Forbid();
            }

            customerQuery = customerQuery.Where(user => user.ZoneId == zoneId
                || user.Meters.Any(meter => meter.ZoneId == zoneId))
                .Where(_ => dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive));
            scopedZoneId = zoneId;
        }

        var customer = await customerQuery.SingleOrDefaultAsync(cancellationToken);
        if (customer is null)
        {
            return NotFound();
        }

        if (customer.IsActive != request.IsActive)
        {
            customer.IsActive = request.IsActive;
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
                Action = request.IsActive ? "Activate" : "Deactivate",
                EntityType = nameof(AppUser),
                EntityId = customer.Id.ToString()
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return Ok(await dbContext.Users
            .AsNoTracking()
            .Where(user => user.Id == id)
            .Select(user => new ZoneCustomerResponse(
                user.Id,
                user.FullName,
                user.Email,
                user.IsActive,
                user.ZoneId,
                user.Meters
                    .Where(meter => scopedZoneId == null || meter.ZoneId == scopedZoneId)
                    .Select(meter => meter.Zone.Name)
                    .FirstOrDefault() ?? (user.Zone == null ? null : user.Zone.Name),
                scopedZoneId == null
                    ? user.Meters.Count
                    : user.Meters.Count(meter => meter.ZoneId == scopedZoneId)))
            .SingleAsync(cancellationToken));
    }
}

public sealed record UpdateZoneCustomerStatusRequest
{
    public required bool IsActive { get; init; }
}

public sealed record ZoneCustomerResponse(
    Guid Id,
    string FullName,
    string Email,
    bool IsActive,
    Guid? ZoneId,
    string? ZoneName,
    int MeterCount);
