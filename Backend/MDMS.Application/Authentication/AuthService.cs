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
            || user.Role != requestedRole
            || (user.Role == UserRole.ZoneAdmin
                && (user.ZoneId is null || user.Zone is null || !user.Zone.IsActive))
            || !passwordHashService.VerifyPassword(user, user.PasswordHash, command.Password))
        {
            return null;
        }

        var token = tokenService.CreateToken(user);
        return new LoginResult(
            token.AccessToken,
            user.FullName,
            user.Email,
            user.Role.ToString(),
            token.ExpiresAtUtc);
    }

    public async Task<LoginResult?> RegisterEndUserAsync(
        RegisterEndUserCommand command,
        CancellationToken cancellationToken)
    {
        var user = new AppUser
        {
            FullName = command.FullName.Trim(),
            Email = command.Email.Trim().ToLowerInvariant(),
            Role = UserRole.EndUser
        };
        user.PasswordHash = passwordHashService.HashPassword(user, command.Password);

        if (!await users.TryAddAsync(user, cancellationToken))
        {
            return null;
        }

        var token = tokenService.CreateToken(user);
        return new LoginResult(
            token.AccessToken,
            user.FullName,
            user.Email,
            user.Role.ToString(),
            token.ExpiresAtUtc);
    }
}
