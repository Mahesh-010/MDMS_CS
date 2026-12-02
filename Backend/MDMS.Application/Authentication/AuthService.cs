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
            || !passwordHashService.VerifyPassword(user, user.PasswordHash, command.Password))
        {
            return null;
        }

        return new LoginResult(
            tokenService.CreateToken(user),
            user.FullName,
            user.Email,
            user.Role.ToString());
    }
}
