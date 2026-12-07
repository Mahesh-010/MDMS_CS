using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Security.Claims;
using MDMS.API.Services;
using MDMS.Application.Authentication;
using MDMS.Application.Common;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/zone-customers")]
[Authorize(Roles = "ZoneAdmin,EnterpriseAdmin")]
public sealed class ZoneCustomersController(
    MdmsDbContext dbContext,
    IPasswordHashService passwordHashService,
    IPasswordResetService passwordResetService,
    UserManager<AppUser>? userManager = null) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<ZoneCustomerResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ZoneCustomerResponse>> CreateCustomer(
        CreateZoneCustomerRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!User.IsInRole(nameof(UserRole.ZoneAdmin)))
        {
            return Forbid();
        }

        if (!Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            || !await dbContext.Zones.AnyAsync(
                zone => zone.Id == zoneId && zone.IsActive,
                cancellationToken))
        {
            return Forbid();
        }

        var email = request.Email.Trim().ToLowerInvariant();
        if (await dbContext.Users.AnyAsync(user => user.Email == email, cancellationToken))
        {
            return Conflict(new { message = "An account with that email already exists." });
        }

        var customer = new AppUser
        {
            FullName = request.FullName.Trim(),
            Email = email,
            UserName = email,
            Role = UserRole.EndUser,
            ZoneId = zoneId,
            IsSetupPending = true
        };
        var temporaryPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        if (userManager is null)
        {
            customer.PasswordHash = passwordHashService.HashPassword(customer, $"Aa1!{temporaryPassword}");
            dbContext.Users.Add(customer);
        }
        else
        {
            var creation = await userManager.CreateAsync(customer, $"Aa1!{temporaryPassword}");
            if (!creation.Succeeded)
                return BadRequest(new { message = "The customer account could not be provisioned." });
            var roleAssignment = await userManager.AddToRoleAsync(customer, UserRole.EndUser.ToString());
            if (!roleAssignment.Succeeded)
            {
                await userManager.DeleteAsync(customer);
                return StatusCode(StatusCodes.Status500InternalServerError, new { message = "The customer role could not be assigned." });
            }
        }
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
            ZoneId = zoneId,
            Action = "Create",
            EntityType = nameof(AppUser),
            EntityId = customer.Id.ToString(),
            Outcome = "Success",
            Details = "Zone Admin provisioned an End-user account."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        await passwordResetService.SendAccountSetupAsync(customer.Id, cancellationToken);

        return StatusCode(
            StatusCodes.Status201Created,
            new ZoneCustomerResponse(
                customer.Id,
                customer.FullName,
                customer.Email,
                customer.IsActive,
                customer.ZoneId,
                null,
                0));
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<ZoneCustomerResponse>>> GetCustomers(
        [FromQuery] Guid? zoneId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null,
        [FromQuery] string? name = null,
        [FromQuery] string? email = null,
        [FromQuery] string? status = null,
        [FromQuery] string sortBy = "name",
        [FromQuery] string sortDirection = "asc",
        CancellationToken cancellationToken = default)
    {
        if (!PagedQuery.Valid(page, pageSize)) return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        status = status?.ToLowerInvariant();
        if (status is not (null or "active" or "inactive")) return BadRequest(new { message = "Choose active or inactive for customer status." });
        var sort = sortBy.ToLowerInvariant();
        var direction = sortDirection.ToLowerInvariant();
        var desc = direction == "desc";
        if (direction is not ("asc" or "desc"))
            return BadRequest(new { message = "Choose asc or desc for sortDirection." });
        if (sort is not ("name" or "email" or "status" or "zone" or "metercount"))
            return BadRequest(new { message = "Choose name, email, status, zone, or meterCount for sortBy." });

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

        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PagedQuery.ContainsPattern(search.Trim());
            query = query.Where(user => EF.Functions.ILike(user.FullName, pattern, "\\") || EF.Functions.ILike(user.Email, pattern, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(name))
        {
            var pattern = PagedQuery.ContainsPattern(name.Trim());
            query = query.Where(user => EF.Functions.ILike(user.FullName, pattern, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(email))
        {
            var pattern = PagedQuery.ContainsPattern(email.Trim());
            query = query.Where(user => EF.Functions.ILike(user.Email, pattern, "\\"));
        }
        if (status is not null) query = query.Where(user => user.IsActive == (status == "active"));

        var totalCount = await query.CountAsync(cancellationToken);
        var selectedPage = PagedQuery.SelectedPage(page, pageSize, totalCount);
        var sorted = (sort, desc) switch
        {
            ("name", false) => query.OrderBy(user => user.FullName),
            ("name", true) => query.OrderByDescending(user => user.FullName),
            ("email", false) => query.OrderBy(user => user.Email),
            ("email", true) => query.OrderByDescending(user => user.Email),
            ("status", false) => query.OrderBy(user => user.IsActive),
            ("status", true) => query.OrderByDescending(user => user.IsActive),
            ("zone", false) => query.OrderBy(user => user.Zone == null ? "" : user.Zone.Name),
            ("zone", true) => query.OrderByDescending(user => user.Zone == null ? "" : user.Zone.Name),
            ("metercount", false) => query.OrderBy(user => user.Meters.Count(meter => scopedZoneId == null || meter.ZoneId == scopedZoneId)),
            ("metercount", true) => query.OrderByDescending(user => user.Meters.Count(meter => scopedZoneId == null || meter.ZoneId == scopedZoneId)),
            _ => query.OrderBy(user => user.FullName)
        };

        var customers = await sorted
            .ThenBy(user => user.Id)
            .Skip((selectedPage - 1) * pageSize)
            .Take(pageSize)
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

        return Ok(new PagedResult<ZoneCustomerResponse>(customers, selectedPage, pageSize, totalCount));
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
            customer.TokenVersion++;
            customer.VersionStamp = Guid.NewGuid();
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
                Action = request.IsActive ? "Activate" : "Deactivate",
                EntityType = nameof(AppUser),
                EntityId = customer.Id.ToString()
            });
            if (userManager is null)
                await dbContext.SaveChangesAsync(cancellationToken);
            else
            {
                var update = await userManager.UpdateAsync(customer);
                if (!update.Succeeded) return Conflict(new { message = "The customer changed concurrently. Refresh and try again." });
            }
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

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ZoneCustomerResponse>> UpdateCustomer(
        Guid id,
        UpdateZoneCustomerRequest request,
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

        var fullName = request.FullName.Trim();
        if (!string.Equals(customer.FullName, fullName, StringComparison.Ordinal))
        {
            customer.FullName = fullName;
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
                ZoneId = scopedZoneId ?? customer.ZoneId,
                Action = "Update",
                EntityType = nameof(AppUser),
                EntityId = customer.Id.ToString(),
                Outcome = "Success",
                Details = "Customer account name updated."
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

public sealed class UpdateZoneCustomerRequest
{
    [Required, StringLength(160, MinimumLength = 2)]
    public string FullName { get; init; } = "";
}

public sealed class CreateZoneCustomerRequest
{
    [Required, StringLength(160, MinimumLength = 2)]
    public string FullName { get; init; } = "";

    [Required, EmailAddress, StringLength(320)]
    public string Email { get; init; } = "";
}

public sealed record ZoneCustomerResponse(
    Guid Id,
    string FullName,
    string Email,
    bool IsActive,
    Guid? ZoneId,
    string? ZoneName,
    int MeterCount);
