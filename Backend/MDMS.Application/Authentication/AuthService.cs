using MDMS.Application.Abstractions;
using MDMS.Domain.Entities;

namespace MDMS.Application.Authentication;

public sealed class AuthService(
    IUserRepository users,
    IPasswordHashService passwordHashService,
    IJwtTokenService tokenService) : IAuthService
{
    public async Task<LoginResult?> AuthenticateAsync(LoginCommand command, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<UserRole>(command.Role, true, out var requestedRole)
            || !Enum.IsDefined(requestedRole))
        {
            return null;
        }

        var normalizedEmail = command.Email.Trim().ToLowerInvariant();
        var user = await users.FindByEmailAsync(normalizedEmail, cancellationToken);
        if (user is null
            || !user.IsActive
            || user.IsSetupPending
            || user.Role != requestedRole
            || (user.Role == UserRole.ZoneAdmin
                && (user.ZoneId is null || user.Zone is null || !user.Zone.IsActive))
            || !passwordHashService.VerifyPassword(user, user.PasswordHash, command.Password))
        {
            if (user is not null)
            {
                await users.AddAuditLogAsync(new AuditLog
                {
                    UserId = user.Id,
                    ZoneId = user.ZoneId,
                    Action = "Login",
                    EntityType = nameof(AppUser),
                    EntityId = user.Id.ToString(),
                    Outcome = "Failed",
                    Details = "Invalid credentials, inactive state, or role mismatch."
                }, cancellationToken);
            }

            return null;
        }

        user.LastLoginAtUtc = DateTimeOffset.UtcNow;
        await users.AddAuditLogAsync(new AuditLog
        {
            UserId = user.Id,
            ZoneId = user.ZoneId,
            Action = "Login",
            EntityType = nameof(AppUser),
            EntityId = user.Id.ToString(),
            Outcome = "Success",
            Details = $"Signed in as {user.Role}."
        }, cancellationToken);

        var token = tokenService.CreateToken(user);
        return new LoginResult(
            token.AccessToken,
            user.FullName,
            user.Email,
            user.Role.ToString(),
            token.ExpiresAtUtc);
    }

    public async Task LogoutAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId, cancellationToken);
        if (user is null)
        {
            return;
        }

        user.TokenVersion++;
        await users.AddAuditLogAsync(new AuditLog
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
