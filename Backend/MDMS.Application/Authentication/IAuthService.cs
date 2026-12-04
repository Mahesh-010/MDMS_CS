namespace MDMS.Application.Authentication;

public interface IAuthService
{
    Task<LoginResult?> AuthenticateAsync(LoginCommand command, CancellationToken cancellationToken);
    Task<LoginResult?> RegisterEndUserAsync(RegisterEndUserCommand command, CancellationToken cancellationToken);
}

public sealed record LoginCommand(string Email, string Password, string Role);

public sealed record LoginResult(string AccessToken, string FullName, string Email, string Role, DateTime ExpiresAtUtc);

public sealed record RegisterEndUserCommand(string FullName, string Email, string Password);
