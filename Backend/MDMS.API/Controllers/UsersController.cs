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

public sealed record UserResponse(
    Guid Id,
    string FullName,
    string Email,
    string Role,
    bool IsActive,
    Guid? ZoneId);
