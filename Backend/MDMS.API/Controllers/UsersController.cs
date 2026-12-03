using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/users")]
[Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
public sealed class UsersController(
    MdmsDbContext dbContext,
    IPasswordHashService passwordHashService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserResponse>>> GetUsers(CancellationToken cancellationToken)
    {
        var users = await dbContext.Users
            .AsNoTracking()
            .OrderBy(user => user.FullName)
            .Select(user => new UserResponse(
                user.Id,
                user.FullName,
                user.Email,
                user.Role.ToString(),
                user.IsActive,
                user.ZoneId))
            .ToListAsync(cancellationToken);

        return Ok(users);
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
        if (!Enum.TryParse<UserRole>(request.Role, true, out var role)
            || role is not (UserRole.EndUser or UserRole.ZoneAdmin))
        {
            return BadRequest(new { message = "Only End-user and Zone Admin accounts can be provisioned here." });
        }

        var email = request.Email.Trim().ToLowerInvariant();
        if (await dbContext.Users.AnyAsync(user => user.Email == email, cancellationToken))
        {
            return Conflict(new { message = "An account with that email already exists." });
        }

        if (role == UserRole.ZoneAdmin && request.ZoneId is null)
        {
            return BadRequest(new { message = "A zone administrator must be assigned to a zone." });
        }

        if (request.ZoneId is Guid zoneId
            && !await dbContext.Zones.AnyAsync(zone => zone.Id == zoneId && zone.IsActive, cancellationToken))
        {
            return BadRequest(new { message = "The selected zone does not exist or is inactive." });
        }

        var user = new AppUser
        {
            FullName = request.FullName.Trim(),
            Email = email,
            Role = role,
            ZoneId = request.ZoneId,
            PasswordHash = ""
        };
        user.PasswordHash = passwordHashService.HashPassword(user, request.Password);
        dbContext.Users.Add(user);
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!),
            Action = "Create",
            EntityType = nameof(AppUser),
            EntityId = user.Id.ToString()
        });
        await dbContext.SaveChangesAsync(cancellationToken);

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
            dbContext.AuditLogs.Add(new AuditLog
            {
                UserId = Guid.TryParse(currentUserId, out var actorId) ? actorId : null,
                Action = request.IsActive ? "Activate" : "Deactivate",
                EntityType = nameof(AppUser),
                EntityId = user.Id.ToString()
            });
            await dbContext.SaveChangesAsync(cancellationToken);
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

        user.PasswordHash = passwordHashService.HashPassword(user, request.Password);
        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
            Action = "ResetPassword",
            EntityType = nameof(AppUser),
            EntityId = user.Id.ToString()
        });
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

    [Required, StringLength(128, MinimumLength = 12)]
    public string Password { get; init; } = "";

    [Required]
    public string Role { get; init; } = "";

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
