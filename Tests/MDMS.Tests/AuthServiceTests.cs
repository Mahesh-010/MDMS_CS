using MDMS.Application.Abstractions;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;

namespace MDMS.Tests;

public sealed class AuthServiceTests
{
    [Fact]
    public async Task AuthenticateIssuesTokenWhenCredentialsAndRoleMatch()
    {
        var user = CreateUser();
        var tokens = new FakeTokenService();
        var service = new AuthService(
            new FakeUserRepository(user),
            new FakePasswordHashService(),
            tokens);

        var result = await service.AuthenticateAsync(
            new LoginCommand("  ADMIN@EXAMPLE.IN ", "correct-password", "ZoneAdmin"),
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("test-token", result.AccessToken);
        Assert.Equal(nameof(UserRole.ZoneAdmin), result.Role);
        Assert.True(result.ExpiresAtUtc > DateTime.UtcNow);
        Assert.Equal(1, tokens.IssuedCount);
    }

    [Theory]
    [InlineData("ZoneAdmin", "incorrect-password", true)]
    [InlineData("EnterpriseAdmin", "correct-password", true)]
    [InlineData("ZoneAdmin", "correct-password", false)]
    [InlineData("NotARole", "correct-password", true)]
    public async Task AuthenticateRejectsInvalidPasswordRoleOrInactiveUser(
        string requestedRole,
        string password,
        bool isActive)
    {
        var tokens = new FakeTokenService();
        var service = new AuthService(
            new FakeUserRepository(CreateUser(isActive)),
            new FakePasswordHashService(),
            tokens);

        var result = await service.AuthenticateAsync(
            new LoginCommand("admin@example.in", password, requestedRole),
            CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, tokens.IssuedCount);
    }

    [Fact]
    public async Task AuthenticateRejectsZoneAdminAssignedToInactiveZone()
    {
        var service = new AuthService(
            new FakeUserRepository(CreateUser(zoneIsActive: false)),
            new FakePasswordHashService(),
            new FakeTokenService());

        var result = await service.AuthenticateAsync(
            new LoginCommand("admin@example.in", "correct-password", "ZoneAdmin"),
            CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task RegisterEndUserCreatesHashedAccountAndIssuesToken()
    {
        var users = new FakeUserRepository();
        var passwords = new FakePasswordHashService();
        var tokens = new FakeTokenService();
        var service = new AuthService(users, passwords, tokens);

        var result = await service.RegisterEndUserAsync(
            new RegisterEndUserCommand("  New Customer ", " CUSTOMER@EXAMPLE.IN ", "a-long-password"),
            CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("New Customer", result.FullName);
        Assert.Equal("customer@example.in", result.Email);
        Assert.Equal(nameof(UserRole.EndUser), result.Role);
        Assert.Equal(1, tokens.IssuedCount);
        Assert.Single(users.Accounts);
        Assert.Equal(UserRole.EndUser, users.Accounts[0].Role);
        Assert.Null(users.Accounts[0].ZoneId);
        Assert.Equal("hashed:a-long-password", users.Accounts[0].PasswordHash);
    }

    [Fact]
    public async Task RegisterEndUserRejectsDuplicateEmailWithoutIssuingToken()
    {
        var users = new FakeUserRepository(CreateUser());
        var tokens = new FakeTokenService();
        var service = new AuthService(
            users,
            new FakePasswordHashService(),
            tokens);

        var result = await service.RegisterEndUserAsync(
            new RegisterEndUserCommand("Another Customer", "ADMIN@example.in", "a-long-password"),
            CancellationToken.None);

        Assert.Null(result);
        Assert.Equal(0, tokens.IssuedCount);
        Assert.Single(users.Accounts);
    }

    private static AppUser CreateUser(bool isActive = true, bool zoneIsActive = true)
    {
        var zoneId = Guid.NewGuid();
        return new AppUser
        {
            FullName = "Zone Operator",
            Email = "admin@example.in",
            Role = UserRole.ZoneAdmin,
            IsActive = isActive,
            PasswordHash = "hashed-password",
            ZoneId = zoneId,
            Zone = new Zone { Id = zoneId, IsActive = zoneIsActive }
        };
    }

    private sealed class FakeTokenService : IJwtTokenService
    {
        public int IssuedCount { get; private set; }

        public IssuedJwtToken CreateToken(AppUser user)
        {
            IssuedCount++;
            return new IssuedJwtToken("test-token", DateTime.UtcNow.AddMinutes(60));
        }
    }

    private sealed class FakePasswordHashService : IPasswordHashService
    {
        public string HashPassword(AppUser user, string password) => $"hashed:{password}";

        public bool VerifyPassword(AppUser user, string passwordHash, string password) =>
            passwordHash == "hashed-password" && password == "correct-password";
    }

    private sealed class FakeUserRepository(params AppUser[] initialUsers) : IUserRepository
    {
        public List<AppUser> Accounts { get; } = [.. initialUsers];

        public Task<AppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
            Task.FromResult(Accounts.SingleOrDefault(user => user.Email == normalizedEmail));

        public Task<bool> AnyUsersAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Accounts.Count != 0);

        public Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AppUser>>(Accounts);

        public Task<bool> TryAddAsync(AppUser newUser, CancellationToken cancellationToken)
        {
            if (Accounts.Any(user => user.Email == newUser.Email))
            {
                return Task.FromResult(false);
            }

            Accounts.Add(newUser);
            return Task.FromResult(true);
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
