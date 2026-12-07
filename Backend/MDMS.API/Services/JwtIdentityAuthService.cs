using MDMS.Application.Abstractions;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace MDMS.API.Services;

/// <summary>Uses ASP.NET Core Identity for credential and role checks while retaining the API's JWT contract.</summary>
public sealed class JwtIdentityAuthService(
    UserManager<AppUser> users,
    IJwtTokenService tokens,
    IUserRepository repository) : IAuthService
{
    public async Task<LoginResult?> AuthenticateAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<UserRole>(command.Role, true, out var requestedRole) || !Enum.IsDefined(requestedRole))
            return null;

        var normalizedEmail = command.Email.Trim();
        var user = await users.FindByEmailAsync(normalizedEmail);
        if (user is null) return null;

        var assignedRoles = await users.GetRolesAsync(user);
        var zoneAvailable = user.Role != UserRole.ZoneAdmin
            || user.ZoneId is not null && await repository.FindByIdAsync(user.Id, cancellationToken) is { Zone.IsActive: true };
        var eligible = user.IsActive && !user.IsSetupPending && user.Role == requestedRole
            && assignedRoles.Contains(user.Role.ToString(), StringComparer.Ordinal) && zoneAvailable;
        var locked = await users.IsLockedOutAsync(user);
        var validPassword = eligible && !locked && await users.CheckPasswordAsync(user, command.Password);

        if (!validPassword)
        {
            if (!locked && !string.IsNullOrEmpty(user.PasswordHash))
                await users.AccessFailedAsync(user);
            await repository.AddAuditLogAsync(new AuditLog
            {
                UserId = user.Id,
                ZoneId = user.ZoneId,
                Action = "Login",
                EntityType = nameof(AppUser),
                EntityId = user.Id.ToString(),
                Outcome = "Failed",
                Details = "Invalid credentials, inactive state, role mismatch, or lockout."
            }, cancellationToken);
            return null;
        }

        await users.ResetAccessFailedCountAsync(user);
        user.LastLoginAtUtc = DateTimeOffset.UtcNow;
        var update = await users.UpdateAsync(user);
        if (!update.Succeeded) return null;

        await repository.AddAuditLogAsync(new AuditLog
        {
            UserId = user.Id,
            ZoneId = user.ZoneId,
            Action = "Login",
            EntityType = nameof(AppUser),
            EntityId = user.Id.ToString(),
            Outcome = "Success",
            Details = $"Signed in as {user.Role}."
        }, cancellationToken);

        var token = tokens.CreateToken(user);
        return new LoginResult(token.AccessToken, user.FullName, user.Email ?? "", user.Role.ToString(), token.ExpiresAtUtc);
    }

    public async Task LogoutAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null) return;

        user.TokenVersion++;
        user.VersionStamp = Guid.NewGuid();
        var update = await users.UpdateAsync(user);
        if (!update.Succeeded) return;
        await repository.AddAuditLogAsync(new AuditLog
        {
            UserId = user.Id,
            ZoneId = user.ZoneId,
            Action = "Logout",
            EntityType = nameof(AppUser),
            EntityId = user.Id.ToString(),
            Outcome = "Success",
            Details = "User signed out and invalidated active tokens."
        }, cancellationToken);
    }
}
