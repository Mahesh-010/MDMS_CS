using MDMS.Domain.Entities;

namespace MDMS.Application.Authentication;

public interface IPasswordHashService
{
    string HashPassword(AppUser user, string password);
    bool VerifyPassword(AppUser user, string passwordHash, string password);
}
