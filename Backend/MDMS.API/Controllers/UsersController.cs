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
[Route("api/users")]
[Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
public sealed class UsersController(
    MdmsDbContext dbContext,
    UserManager<AppUser> userManager,
    IPasswordResetService passwordResetService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<UserResponse>>> GetUsers(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string? search = null,
        [FromQuery] string? name = null,
        [FromQuery] string? email = null,
        [FromQuery] string? role = null,
        [FromQuery] Guid? zoneId = null,
        [FromQuery] string? status = null,
        [FromQuery] bool unassignedZoneAdminsOnly = false,
        [FromQuery] string sortBy = "name",
        [FromQuery] string sortDirection = "asc",
        CancellationToken cancellationToken = default)
    {
        if (!PagedQuery.Valid(page, pageSize)) return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        status = status?.ToLowerInvariant();
        if (status is not (null or "active" or "inactive")) return BadRequest(new { message = "Choose active or inactive for account status." });
        if (role is not null && !Enum.TryParse<UserRole>(role, true, out _)) return BadRequest(new { message = "Choose a valid account role." });
        var query = dbContext.Users.AsNoTracking();
        if (zoneId is Guid selectedZone) query = query.Where(user => user.ZoneId == selectedZone || user.Meters.Any(meter => meter.ZoneId == selectedZone));
        if (unassignedZoneAdminsOnly) query = query.Where(user => user.Role == UserRole.ZoneAdmin && user.IsActive && user.ZoneId == null);
        if (role is not null) { var selectedRole = Enum.Parse<UserRole>(role, true); query = query.Where(user => user.Role == selectedRole); }
        if (status is not null) query = query.Where(user => user.IsActive == (status == "active"));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PagedQuery.ContainsPattern(search.Trim());
            query = query.Where(user => EF.Functions.ILike(user.FullName, pattern, "\\") || EF.Functions.ILike(user.Email, pattern, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(name)) { var pattern = PagedQuery.ContainsPattern(name.Trim()); query = query.Where(user => EF.Functions.ILike(user.FullName, pattern, "\\")); }
        if (!string.IsNullOrWhiteSpace(email)) { var pattern = PagedQuery.ContainsPattern(email.Trim()); query = query.Where(user => EF.Functions.ILike(user.Email, pattern, "\\")); }

        var sort = sortBy.ToLowerInvariant(); var direction = sortDirection.ToLowerInvariant();
        if (sort is not ("name" or "email" or "role" or "zone" or "status") || direction is not ("asc" or "desc"))
            return BadRequest(new { message = "Choose name, email, role, zone, or status and asc or desc direction." });
        var totalCount = await query.CountAsync(cancellationToken);
        var selectedPage = PagedQuery.SelectedPage(page, pageSize, totalCount);
        var sorted = (sort, direction == "desc") switch
        {
            ("name", false) => query.OrderBy(user => user.FullName),
            ("name", true) => query.OrderByDescending(user => user.FullName),
            ("email", false) => query.OrderBy(user => user.Email),
            ("email", true) => query.OrderByDescending(user => user.Email),
            ("role", false) => query.OrderBy(user => user.Role),
            ("role", true) => query.OrderByDescending(user => user.Role),
            ("zone", false) => query.OrderBy(user => user.Zone == null ? "" : user.Zone.Name),
            ("zone", true) => query.OrderByDescending(user => user.Zone == null ? "" : user.Zone.Name),
            ("status", false) => query.OrderBy(user => user.IsActive),
            ("status", true) => query.OrderByDescending(user => user.IsActive),
            _ => query.OrderBy(user => user.FullName)
        };
        var users = await sorted.ThenBy(user => user.Id)
            .Skip((selectedPage - 1) * pageSize).Take(pageSize)
            .Select(user => new UserResponse(
                user.Id,
                user.FullName,
                user.Email,
                user.Role.ToString(),
                user.IsActive,
                user.ZoneId))
            .ToListAsync(cancellationToken);

        return Ok(new PagedResult<UserResponse>(users, selectedPage, pageSize, totalCount));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserResponse>> GetUser(Guid id, CancellationToken cancellationToken)
    {
        var user = await dbContext.Users
            .AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new UserResponse(
                item.Id,
                item.FullName,
                item.Email,
                item.Role.ToString(),
                item.IsActive,
                item.ZoneId))
            .SingleOrDefaultAsync(cancellationToken);

        return user is null ? NotFound() : Ok(user);
    }

    [HttpPost]
    [ProducesResponseType<UserResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<UserResponse>> CreateUser(
        CreateUserRequest request,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        if (await dbContext.Users.AnyAsync(user => user.Email == email, cancellationToken))
        {
            return Conflict(new { message = "An account with that email already exists." });
        }

        if (request.ZoneId is null)
        {
            return BadRequest(new { message = "A zone administrator must be assigned to a zone." });
        }

        var zoneId = request.ZoneId.Value;
        if (!await dbContext.Zones.AnyAsync(
            zone => zone.Id == zoneId && zone.IsActive,
            cancellationToken))
        {
            return BadRequest(new { message = "The selected zone does not exist or is inactive." });
        }

        var user = new AppUser
        {
            FullName = request.FullName.Trim(),
            Email = email,
            UserName = email,
            Role = UserRole.ZoneAdmin,
            ZoneId = zoneId,
            IsSetupPending = true
        };
        var temporaryPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var creation = await userManager.CreateAsync(user, $"Aa1!{temporaryPassword}");
        if (!creation.Succeeded)
            return BadRequest(new { message = "The account could not be provisioned.", errors = creation.Errors.Select(error => error.Code) });
        var roleAssignment = await userManager.AddToRoleAsync(user, UserRole.ZoneAdmin.ToString());
        if (!roleAssignment.Succeeded)
        {
            await userManager.DeleteAsync(user);
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "The account role could not be assigned." });
        }
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
            ZoneId = zoneId,
            Action = "Create",
            EntityType = nameof(AppUser),
            EntityId = user.Id.ToString(),
            Outcome = "Success",
            Details = "Enterprise Admin provisioned a Zone Admin account."
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        await passwordResetService.SendAccountSetupAsync(user.Id, cancellationToken);

        var response = new UserResponse(user.Id, user.FullName, user.Email, user.Role.ToString(), user.IsActive, user.ZoneId);
        return CreatedAtAction(nameof(GetUser), new { id = user.Id }, response);
    }

    [HttpPatch("{id:guid}/status")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserResponse>> UpdateUserStatus(
        Guid id,
        UpdateUserStatusRequest request,
        CancellationToken cancellationToken)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!request.IsActive && Guid.TryParse(currentUserId, out var signedInUserId) && signedInUserId == id)
        {
            return BadRequest(new { message = "You cannot deactivate your own account." });
        }

        var user = await dbContext.Users.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        if (user.IsActive != request.IsActive)
        {
            user.IsActive = request.IsActive;
            user.TokenVersion++;
            user.VersionStamp = Guid.NewGuid();
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = Guid.TryParse(currentUserId, out var actorId) ? actorId : null,
                Action = request.IsActive ? "Activate" : "Deactivate",
                EntityType = nameof(AppUser),
                EntityId = user.Id.ToString()
            });
            var update = await userManager.UpdateAsync(user);
            if (!update.Succeeded) return Conflict(new { message = "The account changed concurrently. Refresh and try again." });
        }

        return Ok(new UserResponse(
            user.Id,
            user.FullName,
            user.Email,
            user.Role.ToString(),
            user.IsActive,
            user.ZoneId));
    }

    [HttpPatch("{id:guid}/password")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserResponse>> ResetUserPassword(
        Guid id,
        ResetUserPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var user = await dbContext.Users.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        user.TokenVersion++;
        user.VersionStamp = Guid.NewGuid();
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
            Action = "ResetPassword",
            EntityType = nameof(AppUser),
            EntityId = user.Id.ToString()
        });
        var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
        var reset = await userManager.ResetPasswordAsync(user, resetToken, request.Password);
        if (!reset.Succeeded)
            return BadRequest(new { message = "The password does not meet the account policy.", errors = reset.Errors.Select(error => error.Code) });
        await dbContext.SaveChangesAsync(cancellationToken);

        return Ok(new UserResponse(
            user.Id,
            user.FullName,
            user.Email,
            user.Role.ToString(),
            user.IsActive,
            user.ZoneId));
    }
}

public sealed class CreateUserRequest
{
    [Required, StringLength(160, MinimumLength = 2)]
    public string FullName { get; init; } = "";

    [Required, EmailAddress, StringLength(320)]
    public string Email { get; init; } = "";

    public Guid? ZoneId { get; init; }
}

/// <summary>Sets whether a user account can sign in.</summary>
public sealed record UpdateUserStatusRequest
{
    /// <summary>True to activate the account; false to deactivate it.</summary>
    public required bool IsActive { get; init; }
}

/// <summary>Sets a new password for an existing user account.</summary>
public sealed record ResetUserPasswordRequest
{
    /// <summary>The new password, with at least 12 characters.</summary>
    [Required, StringLength(128, MinimumLength = 12)]
    public required string Password { get; init; }
}

/// <summary>Represents a user account in the enterprise directory.</summary>
public sealed record UserResponse(
    Guid Id,
    string FullName,
    string Email,
    string Role,
    bool IsActive,
    Guid? ZoneId);
