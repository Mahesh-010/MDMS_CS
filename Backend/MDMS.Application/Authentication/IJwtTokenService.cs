using MDMS.Domain.Entities;

namespace MDMS.Application.Authentication;

public interface IJwtTokenService
{
    IssuedJwtToken CreateToken(AppUser user);
}

public sealed record IssuedJwtToken(string AccessToken, DateTime ExpiresAtUtc);
