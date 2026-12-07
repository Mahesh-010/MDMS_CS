namespace MDMS.Application.Authentication;

public interface IAuthService
{
    Task<LoginResult?> AuthenticateAsync(LoginCommand command, CancellationToken cancellationToken);
    Task LogoutAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed record LoginCommand(string Email, string Password, string Role);

public sealed record LoginResult(string AccessToken, string FullName, string Email, string Role, DateTime ExpiresAtUtc);
