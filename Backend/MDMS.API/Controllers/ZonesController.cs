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
[Route("api/zones")]
[Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
public sealed class ZonesController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<ZoneResponse>>> GetZones(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null,
        [FromQuery] string? name = null,
        [FromQuery] string? location = null,
        [FromQuery] string? status = null,
        [FromQuery] string sortBy = "name",
        [FromQuery] string sortDirection = "asc",
        CancellationToken cancellationToken = default)
    {
        if (!PagedQuery.Valid(page, pageSize)) return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        status = status?.ToLowerInvariant();
        if (status is not (null or "active" or "inactive")) return BadRequest(new { message = "Choose active or inactive for zone status." });
        var sort = sortBy.ToLowerInvariant(); var direction = sortDirection.ToLowerInvariant();
        if (sort is not ("name" or "location" or "status" or "meters" or "customers") || direction is not ("asc" or "desc"))
            return BadRequest(new { message = "Choose name, location, status, meters, or customers and asc or desc direction." });
        var query = dbContext.Zones.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PagedQuery.ContainsPattern(search.Trim());
            query = query.Where(zone => EF.Functions.ILike(zone.Code, pattern, "\\") || EF.Functions.ILike(zone.Name, pattern, "\\")
                || EF.Functions.ILike(zone.City, pattern, "\\") || EF.Functions.ILike(zone.State, pattern, "\\") || EF.Functions.ILike(zone.Pincode, pattern, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(name)) { var pattern = PagedQuery.ContainsPattern(name.Trim()); query = query.Where(zone => EF.Functions.ILike(zone.Name, pattern, "\\")); }
        if (!string.IsNullOrWhiteSpace(location))
        {
            var pattern = PagedQuery.ContainsPattern(location.Trim());
            query = query.Where(zone => EF.Functions.ILike(zone.City, pattern, "\\") || EF.Functions.ILike(zone.State, pattern, "\\") || EF.Functions.ILike(zone.Pincode, pattern, "\\"));
        }
        if (status is not null) query = query.Where(zone => zone.IsActive == (status == "active"));
        var totalCount = await query.CountAsync(cancellationToken);
        var selectedPage = PagedQuery.SelectedPage(page, pageSize, totalCount);
        var sorted = (sort, direction == "desc") switch
        {
            ("name", false) => query.OrderBy(zone => zone.Name),
            ("name", true) => query.OrderByDescending(zone => zone.Name),
            ("location", false) => query.OrderBy(zone => zone.City).ThenBy(zone => zone.State),
            ("location", true) => query.OrderByDescending(zone => zone.City).ThenByDescending(zone => zone.State),
            ("status", false) => query.OrderBy(zone => zone.IsActive),
            ("status", true) => query.OrderByDescending(zone => zone.IsActive),
            ("meters", false) => query.OrderBy(zone => zone.Meters.Count),
            ("meters", true) => query.OrderByDescending(zone => zone.Meters.Count),
            ("customers", false) => query.OrderBy(zone => zone.Users.Count(user => user.Role == UserRole.EndUser && user.IsActive)),
            ("customers", true) => query.OrderByDescending(zone => zone.Users.Count(user => user.Role == UserRole.EndUser && user.IsActive)),
            _ => query.OrderBy(zone => zone.Name)
        };
        var zones = await sorted.ThenBy(zone => zone.Id).Skip((selectedPage - 1) * pageSize).Take(pageSize)
            .Select(zone => new ZoneResponse(
                zone.Id,
                zone.Code,
                zone.Name,
                zone.City,
                zone.State,
                zone.IsActive,
                zone.Meters.Count,
                zone.Latitude,
                zone.Longitude,
                zone.Pincode,
                zone.Description,
                zone.ConcurrencyStamp,
                zone.Users.Where(user => user.Role == UserRole.ZoneAdmin && user.IsActive).Select(user => (Guid?)user.Id).FirstOrDefault(),
                zone.Users.Where(user => user.Role == UserRole.ZoneAdmin && user.IsActive).Select(user => user.FullName).FirstOrDefault(),
                zone.Users.Count(user => user.Role == UserRole.EndUser && user.IsActive)))
            .ToListAsync(cancellationToken);

        return Ok(new PagedResult<ZoneResponse>(zones, selectedPage, pageSize, totalCount));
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
                item.Meters.Count,
                item.Latitude,
                item.Longitude,
                item.Pincode,
                item.Description,
                item.ConcurrencyStamp,
                item.Users.Where(user => user.Role == UserRole.ZoneAdmin && user.IsActive).Select(user => (Guid?)user.Id).FirstOrDefault(),
                item.Users.Where(user => user.Role == UserRole.ZoneAdmin && user.IsActive).Select(user => user.FullName).FirstOrDefault(),
                item.Users.Count(user => user.Role == UserRole.EndUser && user.IsActive)))
            .SingleOrDefaultAsync(cancellationToken);

        return zone is null ? NotFound() : Ok(zone);
    }

    [HttpGet("map")]
    [ProducesResponseType<IReadOnlyList<ZoneMapMarker>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ZoneMapMarker>>> GetMapMarkers(CancellationToken cancellationToken)
    {
        var monthStart = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var fromUtc = new DateTimeOffset(monthStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var toUtc = DateTimeOffset.UtcNow;
        var markers = await dbContext.Zones.AsNoTracking().Where(zone => zone.IsActive && zone.Latitude != null && zone.Longitude != null)
            .OrderBy(zone => zone.Name)
            .Select(zone => new ZoneMapMarker(
                zone.Id, zone.Name, zone.City, zone.Latitude!.Value, zone.Longitude!.Value,
                dbContext.Users.Count(user => user.Role == UserRole.EndUser && user.IsActive
                    && (user.ZoneId == zone.Id || user.Meters.Any(meter => meter.ZoneId == zone.Id))),
                zone.Meters.SelectMany(meter => meter.Readings)
                    .Where(reading => reading.ReadAtUtc >= fromUtc && reading.ReadAtUtc < toUtc)
                    .Sum(reading => (decimal?)reading.ConsumptionKwh) ?? 0m,
                dbContext.Alerts.Count(alert => alert.ZoneId == zone.Id && alert.Severity == "Critical" && alert.Status != "Resolved")))
            .ToListAsync(cancellationToken);
        return Ok(markers);
    }

    [HttpGet("{id:guid}/summary")]
    public async Task<ActionResult<ZoneSummaryResponse>> GetSummary(Guid id, CancellationToken cancellationToken)
    {
        if (!await dbContext.Zones.AnyAsync(zone => zone.Id == id, cancellationToken)) return NotFound();
        var monthStart = new DateTimeOffset(new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc));
        var meters = dbContext.Meters.Where(meter => meter.ZoneId == id);
        var result = new ZoneSummaryResponse(
            await meters.CountAsync(cancellationToken),
            await dbContext.Users.CountAsync(user => (user.ZoneId == id || user.Meters.Any(meter => meter.ZoneId == id)) && user.Role == UserRole.EndUser && user.IsActive, cancellationToken),
            await dbContext.Alerts.CountAsync(alert => alert.ZoneId == id && alert.Severity == "Critical" && alert.Status != "Resolved", cancellationToken),
            await dbContext.MeterReadings.Where(reading => reading.Meter.ZoneId == id && reading.ReadAtUtc >= monthStart).SumAsync(reading => (decimal?)reading.ConsumptionKwh, cancellationToken) ?? 0m);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType<ZoneResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ZoneResponse>> CreateZone(
        SaveZoneRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidCoordinates(request.Latitude, request.Longitude))
        {
            return BadRequest(new { message = "Provide both latitude and longitude within valid ranges." });
        }
        var admin = await GetAssignableAdminAsync(request.AdminId, null, cancellationToken);
        if (request.AdminId is not null && admin is null) return BadRequest(new { message = "Select an active, unassigned Zone Admin." });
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
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            Pincode = request.Pincode,
            Description = request.Description.Trim(),
            IsActive = request.IsActive
        };
        if (admin is not null) admin.ZoneId = zone.Id;
        dbContext.Zones.Add(zone);
        AddAuditLog("Create", zone.Id);
        await dbContext.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(GetZone), new { id = zone.Id }, ToResponse(zone, 0, 0, admin));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ZoneResponse>> UpdateZone(
        Guid id,
        SaveZoneRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidCoordinates(request.Latitude, request.Longitude))
        {
            return BadRequest(new { message = "Provide both latitude and longitude within valid ranges." });
        }
        var zone = await dbContext.Zones.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (zone is null)
        {
            return NotFound();
        }
        if (request.ConcurrencyStamp != zone.ConcurrencyStamp)
            return Conflict(new { message = "This zone was changed by someone else. Refresh and try again." });

        var code = request.Code.Trim().ToUpperInvariant();
        if (await dbContext.Zones.AnyAsync(item => item.Id != id && item.Code == code, cancellationToken))
        {
            return Conflict(new { message = "A zone with that code already exists." });
        }

        var admin = await GetAssignableAdminAsync(request.AdminId, id, cancellationToken);
        if (request.AdminId is not null && admin is null) return BadRequest(new { message = "Select an active Zone Admin who is not assigned to another zone." });

        var previousAdmin = await dbContext.Users.FirstOrDefaultAsync(user => user.ZoneId == id && user.Role == UserRole.ZoneAdmin, cancellationToken);
        if (previousAdmin is not null && previousAdmin.Id != request.AdminId) previousAdmin.ZoneId = null;
        if (admin is not null) admin.ZoneId = id;

        zone.Code = code;
        zone.Name = request.Name.Trim();
        zone.City = request.City.Trim();
        zone.State = request.State.Trim();
        zone.Latitude = request.Latitude;
        zone.Longitude = request.Longitude;
        zone.Pincode = request.Pincode;
        zone.Description = request.Description.Trim();
        zone.IsActive = request.IsActive;
        zone.ConcurrencyStamp = Guid.NewGuid();
        AddAuditLog("Update", zone.Id);
        try { await dbContext.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return Conflict(new { message = "This zone was changed by someone else. Refresh and try again." }); }

        var meterCount = await dbContext.Meters.CountAsync(meter => meter.ZoneId == id, cancellationToken);
        var customerCount = await dbContext.Users.CountAsync(user => (user.ZoneId == id || user.Meters.Any(meter => meter.ZoneId == id)) && user.Role == UserRole.EndUser && user.IsActive, cancellationToken);
        return Ok(ToResponse(zone, meterCount, customerCount, admin));
    }

    [HttpPatch("{id:guid}/status")]
    public async Task<IActionResult> UpdateZoneStatus(Guid id, UpdateZoneStatusRequest request, CancellationToken cancellationToken)
    {
        var zone = await dbContext.Zones.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (zone is null) return NotFound();
        if (zone.IsActive != request.IsActive)
        {
            zone.IsActive = request.IsActive;
            zone.ConcurrencyStamp = Guid.NewGuid();
            AddAuditLog(request.IsActive ? "Activate" : "Deactivate", id);
            try { await dbContext.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateConcurrencyException) { return Conflict(new { message = "This zone was changed by someone else. Refresh and try again." }); }
        }
        return Ok(new { zone.Id, zone.IsActive, MeterCount = await dbContext.Meters.CountAsync(meter => meter.ZoneId == id, cancellationToken) });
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
            zone.ConcurrencyStamp = Guid.NewGuid();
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

    private async Task<AppUser?> GetAssignableAdminAsync(Guid? adminId, Guid? currentZoneId, CancellationToken ct) =>
        adminId is null ? null : await dbContext.Users.SingleOrDefaultAsync(user => user.Id == adminId
            && user.Role == UserRole.ZoneAdmin && user.IsActive
            && (user.ZoneId == null || user.ZoneId == currentZoneId), ct);

    private static ZoneResponse ToResponse(Zone zone, int meterCount, int customerCount, AppUser? admin) =>
        new(zone.Id, zone.Code, zone.Name, zone.City, zone.State, zone.IsActive, meterCount, zone.Latitude, zone.Longitude,
            zone.Pincode, zone.Description, zone.ConcurrencyStamp, admin?.Id, admin?.FullName, customerCount);

    private static bool ValidCoordinates(double? latitude, double? longitude) =>
        (latitude is null && longitude is null)
        || (latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180);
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

    [Range(-90, 90)] public double? Latitude { get; init; }
    [Range(-180, 180)] public double? Longitude { get; init; }

    [Required, RegularExpression("^\\d{6}$")] public string Pincode { get; init; } = "";
    [StringLength(500)] public string Description { get; init; } = "";
    public Guid? AdminId { get; init; }
    public Guid ConcurrencyStamp { get; init; }

    public bool IsActive { get; init; } = true;
}

public sealed record ZoneResponse(
    Guid Id,
    string Code,
    string Name,
    string City,
    string State,
    bool IsActive,
    int MeterCount,
    double? Latitude,
    double? Longitude,
    string Pincode,
    string Description,
    Guid ConcurrencyStamp,
    Guid? AdminId,
    string? AdminName,
    int CustomerCount);

public sealed record UpdateZoneStatusRequest { public required bool IsActive { get; init; } }
public sealed record ZoneSummaryResponse(int MeterCount, int CustomerCount, int CriticalAlertCount, decimal MonthlyConsumptionKwh);

public sealed record ZoneMapMarker(Guid Id, string Name, string City, double Latitude, double Longitude, int CustomerCount, decimal MonthlyConsumptionKwh, int CriticalAlertCount);
