using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace MDMS.API.Services;

public sealed class IdentityPasswordHashService(IPasswordHasher<AppUser> passwordHasher) : IPasswordHashService
{
    public string HashPassword(AppUser user, string password) =>
        passwordHasher.HashPassword(user, password);

    public bool VerifyPassword(AppUser user, string passwordHash, string password) =>
        passwordHasher.VerifyHashedPassword(user, passwordHash, password) != PasswordVerificationResult.Failed;
}
