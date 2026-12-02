using MDMS.Domain.Entities;

namespace MDMS.Application.Authentication;

public interface IJwtTokenService
{
    string CreateToken(AppUser user);
}
