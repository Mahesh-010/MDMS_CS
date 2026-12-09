using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using MDMS.Application.Common;
using MDMS.Application.Messaging;
using MDMS.API.Messaging;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/meters")]
[Authorize(Roles = "ZoneAdmin,EnterpriseAdmin")]
public sealed class MetersController(MdmsDbContext dbContext, IMeterCommandPublisher commandPublisher) : ControllerBase
{
    [HttpGet("export.csv")]
    public async Task<IActionResult> ExportCsv([FromQuery] string? search, [FromQuery] string? status, CancellationToken ct)
    {
        var query = ApplyZoneScope(dbContext.Meters.AsNoTracking());
        if (!string.IsNullOrWhiteSpace(search))
        {
            var value = search.Trim();
            query = query.Where(meter => meter.SerialNumber.Contains(value) || meter.Owner.FullName.Contains(value) || meter.Address.Contains(value));
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!IsValidStatus(status)) return BadRequest(new { message = "Choose Active, Pending, or Deactivated for meter status." });
            query = query.Where(meter => meter.Status == status);
        }
        var records = await query.OrderBy(meter => meter.SerialNumber)
            .Select(meter => new { meter.SerialNumber, Owner = meter.Owner.FullName, Zone = meter.Zone.Name, meter.Address, meter.Status, meter.InstalledOn })
            .ToListAsync(ct);
        var csv = new StringBuilder("Meter ID,Customer,Zone,Address,Status,Installed On\r\n");
        foreach (var row in records)
        {
            csv.Append(CsvWriter.Row(row.SerialNumber, row.Owner, row.Zone, row.Address, row.Status, row.InstalledOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).Append("\r\n");
        }
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv; charset=utf-8", "meters.csv");
    }

    [HttpPost("bulk-deactivate")]
    [ProducesResponseType<BulkMeterDeactivationResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<BulkMeterDeactivationResponse>> BulkDeactivate(
        BulkMeterDeactivationRequest request, CancellationToken ct)
    {
        var ids = request.MeterIds.Distinct().ToArray();
        if (ids.Length == 0 || ids.Length > 100)
            return BadRequest(new { message = "Select between 1 and 100 meters." });
        var scoped = ApplyZoneScope(dbContext.Meters).Where(meter => ids.Contains(meter.Id));
        var meters = await scoped.ToListAsync(ct);
        if (meters.Count != ids.Length) return Forbid();
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        var changed = 0;
        foreach (var meter in meters.Where(meter => meter.Status != "Deactivated"))
        {
            meter.Status = "Deactivated";
            AddAuditLog("BulkDeactivate", meter.Id);
            changed++;
        }
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Ok(new BulkMeterDeactivationResponse(ids.Length, changed, ids.Length - changed));
    }

    [HttpPost("bulk-commands")]
    [ProducesResponseType<BulkMeterCommandResponse>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<BulkMeterCommandResponse>> QueueBulkCommands(
        BulkMeterCommandRequest request, CancellationToken ct)
    {
        var ids = request.MeterIds.Distinct().ToArray();
        if (ids.Length == 0 || ids.Length > 100)
            return BadRequest(new { message = "Select between 1 and 100 meters." });
        if (request.Command is not ("Ping Meter" or "Request Latest Reading"))
            return BadRequest(new { message = "Choose Ping Meter or Request Latest Reading." });
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId))
            return Unauthorized();

        var meters = await ApplyZoneScope(dbContext.Meters).Where(meter => ids.Contains(meter.Id)).ToListAsync(ct);
        if (meters.Count != ids.Length) return Forbid();
        var batch = new BulkCommandRequest { RequestedByUserId = actorId, Command = request.Command, TotalCommands = meters.Count };
        dbContext.BulkCommandRequests.Add(batch);
        var commands = meters.Select(meter => new MeterCommand
        {
            MeterId = meter.Id,
            RequestedByUserId = actorId,
            BulkCommandRequestId = batch.Id,
            Command = request.Command
        }).ToArray();
        dbContext.MeterCommands.AddRange(commands);
        await dbContext.SaveChangesAsync(ct);
        batch.Status = "Queued";
        await dbContext.SaveChangesAsync(ct);
        foreach (var command in commands)
        {
            await commandPublisher.PublishAsync(new MeterCommandMessage(command.Id, command.MeterId, command.Command), ct);
        }
        return Accepted(new BulkMeterCommandResponse(batch.Id, commands.Length, commands.Select(command => command.Id).ToArray()));
    }

    [HttpGet("bulk-commands/{requestId:guid}")]
    public async Task<ActionResult<BulkCommandRequestResponse>> GetBulkCommandRequest(Guid requestId, CancellationToken ct)
    {
        var result = await dbContext.BulkCommandRequests.AsNoTracking().Where(request => request.Id == requestId)
            .Where(request => request.Commands.All(command => ApplyZoneScope(dbContext.Meters).Any(meter => meter.Id == command.MeterId)))
            .Select(request => new BulkCommandRequestResponse(request.Id, request.Command, request.Status,
                request.TotalCommands, request.SucceededCommands, request.FailedCommands, request.RequestedAtUtc,
                request.CompletedAtUtc, request.Commands.OrderBy(command => command.Meter.SerialNumber).Select(command =>
                    new MeterCommandResponse(command.Id, command.MeterId, command.Meter.SerialNumber, command.Command,
                        command.Status, command.RequestedAtUtc, command.CompletedAtUtc, command.ErrorMessage)).ToArray()))
            .SingleOrDefaultAsync(ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("commands/{commandId:guid}")]
    public async Task<ActionResult<MeterCommandResponse>> GetCommand(Guid commandId, CancellationToken ct)
    {
        var command = await dbContext.MeterCommands.AsNoTracking()
            .Where(item => item.Id == commandId)
            .Where(item => ApplyZoneScope(dbContext.Meters).Any(meter => meter.Id == item.MeterId))
            .Select(item => new MeterCommandResponse(item.Id, item.MeterId, item.Meter.SerialNumber,
                item.Command, item.Status, item.RequestedAtUtc, item.CompletedAtUtc, item.ErrorMessage))
            .SingleOrDefaultAsync(ct);
        return command is null ? NotFound() : Ok(command);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MeterResponse>>> GetMeters(
        [FromQuery] string? search,
        [FromQuery] string? status,
        [FromQuery] Guid? zoneId = null,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string sortBy = "serialNumber",
        [FromQuery] string sortDirection = "asc",
        CancellationToken cancellationToken = default)
    {
        var paginated = page.HasValue || pageSize.HasValue;
        var pageNumber = page ?? 1;
        var requestedPageSize = pageSize ?? 50;
        if (pageNumber < 1 || requestedPageSize is < 1 or > 100)
        {
            return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        }

        if (sortBy is not ("serialNumber" or "owner" or "zone" or "status" or "address" or "installedOn")
            || sortDirection is not ("asc" or "desc"))
        {
            return BadRequest(new { message = "Choose an allowed sort field and asc or desc direction." });
        }
        var query = ApplyZoneScope(dbContext.Meters.AsNoTracking());
        if (zoneId is Guid requestedZoneId) query = query.Where(meter => meter.ZoneId == requestedZoneId);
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

        var totalCount = await query.CountAsync(cancellationToken);
        query = (sortBy, sortDirection) switch
        {
            ("owner", "desc") => query.OrderByDescending(meter => meter.Owner.FullName),
            ("owner", _) => query.OrderBy(meter => meter.Owner.FullName),
            ("zone", "desc") => query.OrderByDescending(meter => meter.Zone.Name),
            ("zone", _) => query.OrderBy(meter => meter.Zone.Name),
            ("status", "desc") => query.OrderByDescending(meter => meter.Status),
            ("status", _) => query.OrderBy(meter => meter.Status),
            ("address", "desc") => query.OrderByDescending(meter => meter.Address),
            ("address", _) => query.OrderBy(meter => meter.Address),
            ("installedOn", "desc") => query.OrderByDescending(meter => meter.InstalledOn),
            ("installedOn", _) => query.OrderBy(meter => meter.InstalledOn),
            (_, "desc") => query.OrderByDescending(meter => meter.SerialNumber),
            _ => query.OrderBy(meter => meter.SerialNumber)
        };
        Response.Headers["X-Total-Count"] = totalCount.ToString(CultureInfo.InvariantCulture);
        if (paginated) query = query.Skip((pageNumber - 1) * requestedPageSize).Take(requestedPageSize);
        var meters = await query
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

public sealed record BulkMeterDeactivationRequest
{
    [Required, MinLength(1), MaxLength(100)] public IReadOnlyList<Guid> MeterIds { get; init; } = [];
}
public sealed record BulkMeterDeactivationResponse(int Requested, int Deactivated, int AlreadyDeactivated);

/// <summary>Queues one device command for each selected meter.</summary>
public sealed record BulkMeterCommandRequest
{
    [Required, MinLength(1), MaxLength(100)] public IReadOnlyList<Guid> MeterIds { get; init; } = [];
    [Required, StringLength(64)] public string Command { get; init; } = "Ping Meter";
}

/// <summary>Represents a batch of queued meter commands.</summary>
public sealed record BulkMeterCommandResponse(Guid RequestId, int Queued, IReadOnlyList<Guid> CommandIds);

/// <summary>Represents the current state of a meter command.</summary>
public sealed record MeterCommandResponse(Guid Id, Guid MeterId, string MeterSerialNumber, string Command,
    string Status, DateTimeOffset RequestedAtUtc, DateTimeOffset? CompletedAtUtc, string? ErrorMessage);

public sealed record BulkCommandRequestResponse(Guid Id, string Command, string Status, int TotalCommands,
    int SucceededCommands, int FailedCommands, DateTimeOffset RequestedAtUtc, DateTimeOffset? CompletedAtUtc,
    IReadOnlyList<MeterCommandResponse> Commands);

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
