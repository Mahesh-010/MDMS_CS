extern alias MDMSApi;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Web;
using MDMS.API.Services;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MDMS.Tests;

[Collection("API integration")]
public sealed class IdentityIntegrationTests : IAsyncLifetime
{
    private const string Password = "Good-password-123!";
    private readonly IdentityApiFactory _factory = new();
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task IdentityLoginAndLogoutKeepJwtContractAndRevokeToken()
    {
        var user = await CreateUserAsync("jwt-user@example.test", UserRole.EndUser, Password);
        var login = await _client.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = Password, role = "EndUser" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var result = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result.AccessToken));

        using var billsBeforeLogout = await SendAuthorizedAsync(HttpMethod.Get, "/api/bills", result.AccessToken);
        Assert.True(billsBeforeLogout.StatusCode == HttpStatusCode.OK,
            $"Expected valid login token to reach bills; got {(int)billsBeforeLogout.StatusCode}: {await billsBeforeLogout.Content.ReadAsStringAsync()}");
        using var logout = await SendAuthorizedAsync(HttpMethod.Post, "/api/auth/logout", result.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var billsAfterLogout = await SendAuthorizedAsync(HttpMethod.Get, "/api/bills", result.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, billsAfterLogout.StatusCode);
    }

    [Fact]
    public async Task ExistingIdentityCompatiblePasswordHashRemainsUsableAndUnchangedOnLogin()
    {
        var user = await CreateUserAsync("existing-hash@example.test", UserRole.EndUser, Password);
        var originalHash = user.PasswordHash;

        using var login = await _client.PostAsJsonAsync("/api/auth/login", new
        {
            email = user.Email,
            password = Password,
            role = "EndUser"
        });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var persisted = await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>()
            .FindByEmailAsync(user.Email!);
        Assert.NotNull(persisted);
        Assert.Equal(originalHash, persisted.PasswordHash);
    }

    [Fact]
    public async Task IdentityBackedPasswordResetPreservesOneTimeResetFlow()
    {
        var user = await CreateUserAsync("reset-user@example.test", UserRole.EndUser, Password);
        string? resetUrl;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var reset = scope.ServiceProvider.GetRequiredService<IPasswordResetService>();
            await reset.RequestAsync(user.Email!, CancellationToken.None);
            resetUrl = _factory.EmailSender.LastUrl;
        }

        Assert.NotNull(resetUrl);
        var rawToken = HttpUtility.ParseQueryString(new Uri(resetUrl).Query)["token"];
        Assert.False(string.IsNullOrWhiteSpace(rawToken));
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var reset = scope.ServiceProvider.GetRequiredService<IPasswordResetService>();
            var result = await reset.ResetAsync(user.Email!, rawToken!, "Changed-password-456!", CancellationToken.None);
            Assert.True(result.Succeeded, result.ErrorMessage);
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var persisted = await users.FindByEmailAsync(user.Email!);
            Assert.NotNull(persisted);
            Assert.True(await users.CheckPasswordAsync(persisted, "Changed-password-456!"));
            Assert.False(await users.CheckPasswordAsync(persisted, Password));
        }
    }

    [Fact]
    public async Task AccountDeactivationAndReactivationInvalidatePreviouslyIssuedJwt()
    {
        var enterprise = await CreateUserAsync("identity-admin@example.test", UserRole.EnterpriseAdmin, Password);
        var customer = await CreateUserAsync("activated-customer@example.test", UserRole.EndUser, Password);
        string adminToken;
        string customerToken;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var tokens = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
            adminToken = tokens.CreateToken(enterprise).AccessToken;
            customerToken = tokens.CreateToken(customer).AccessToken;
        }

        using var deactivate = await SendAuthorizedAsync(HttpMethod.Patch,
            $"/api/users/{customer.Id}/status", adminToken, new { isActive = false });
        Assert.True(deactivate.StatusCode == HttpStatusCode.OK,
            $"Expected Enterprise Admin token to reach user status; got {(int)deactivate.StatusCode}: {await deactivate.Content.ReadAsStringAsync()}");
        using var denied = await SendAuthorizedAsync(HttpMethod.Get, "/api/bills", customerToken);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var activate = await SendAuthorizedAsync(HttpMethod.Patch,
            $"/api/users/{customer.Id}/status", adminToken, new { isActive = true });
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);
        using var stillDenied = await SendAuthorizedAsync(HttpMethod.Get, "/api/bills", customerToken);
        Assert.Equal(HttpStatusCode.Unauthorized, stillDenied.StatusCode);

        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        Assert.True((await db.Users.SingleAsync(user => user.Id == customer.Id)).IsActive);
    }

    private async Task<AppUser> CreateUserAsync(string email, UserRole role, string password)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var roleName = role.ToString();
        if (!await roles.RoleExistsAsync(roleName))
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(roleName))).Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { FullName = email, Email = email, UserName = email, Role = role };
        var created = await users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join(", ", created.Errors.Select(error => error.Code)));
        var assigned = await users.AddToRoleAsync(user, roleName);
        Assert.True(assigned.Succeeded, string.Join(", ", assigned.Errors.Select(error => error.Code)));
        return user;
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string path, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private sealed record LoginResponse(string AccessToken, string FullName, string Email, string Role, DateTime ExpiresAtUtc);

    private sealed class IdentityApiFactory : WebApplicationFactory<MDMSApi::Program>
    {
        private readonly string _databaseName = "identity-tests-" + Guid.NewGuid().ToString("N");
        public TestEmailSender EmailSender { get; } = new();

        public IdentityApiFactory()
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Testing");
            Environment.SetEnvironmentVariable("ConnectionStrings__MDMS", "Host=localhost;Database=identity_tests;Username=test;Password=test");
            Environment.SetEnvironmentVariable("PasswordReset__ResetPageUrl", "https://localhost/Auth/ResetPassword");
            Environment.SetEnvironmentVariable("Jwt__SigningKey", "identity-integration-test-signing-key-32-bytes-minimum");
            Environment.SetEnvironmentVariable("Jwt__Issuer", "MDMS.API");
            Environment.SetEnvironmentVariable("Jwt__Audience", "MDMS.Client");
            Environment.SetEnvironmentVariable("Jwt__ExpiryMinutes", "60");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MDMS"] = "Host=localhost;Database=identity_tests;Username=test;Password=test",
                ["Jwt:SigningKey"] = "identity-integration-test-signing-key-32-bytes-minimum",
                ["Jwt:Issuer"] = "MDMS.API",
                ["Jwt:Audience"] = "MDMS.Client",
                ["Jwt:ExpiryMinutes"] = "60",
                ["PasswordReset:ResetPageUrl"] = "https://localhost/Auth/ResetPassword",
                ["SampleData:Enabled"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<MdmsDbContext>>();
                foreach (var descriptor in services.Where(descriptor => descriptor.ServiceType.IsGenericType
                    && descriptor.ServiceType.GetGenericTypeDefinition().Name.StartsWith("IDbContextOptionsConfiguration", StringComparison.Ordinal)).ToArray())
                    services.Remove(descriptor);
                services.AddDbContext<MdmsDbContext>(options => options.UseInMemoryDatabase(_databaseName));
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(EmailSender);
            });
        }
    }

    public sealed class TestEmailSender : IEmailSender
    {
        public string? LastUrl { get; private set; }
        public ValueTask EnqueuePasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken)
        {
            LastUrl = resetUrl;
            return ValueTask.CompletedTask;
        }
        public ValueTask EnqueueAccountSetupAsync(string email, string fullName, string setupUrl, CancellationToken cancellationToken)
        {
            LastUrl = setupUrl;
            return ValueTask.CompletedTask;
        }
    }
}
