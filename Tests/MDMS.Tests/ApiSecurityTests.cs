extern alias MDMSApi;

using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using MDMS.API.Services;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.JsonWebTokens;

namespace MDMS.Tests;

[Collection("API integration")]
public sealed class ApiSecurityTests : IAsyncLifetime
{
    private const string SigningKey = "test-signing-key-at-least-32-bytes-long!!";
    private const string Issuer = "MDMS.API";
    private const string Audience = "MDMS.Client";
    private readonly ApiFactory _factory = new();
    private HttpClient _client = null!;
    private Zone _zoneA = null!;
    private Zone _zoneB = null!;
    private AppUser _zoneAdminA = null!;
    private AppUser _zoneAdminB = null!;
    private AppUser _customer1 = null!;
    private AppUser _customer2 = null!;
    private AppUser _enterpriseAdmin = null!;
    private Meter _meterA = null!;
    private Meter _meterB = null!;
    private Bill _billA = null!;
    private Bill _billB = null!;

    public async Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();

        _zoneA = new Zone { Code = "ZONE-A", Name = "Zone A", City = "Mangaluru", State = "Karnataka" };
        _zoneB = new Zone { Code = "ZONE-B", Name = "Zone B", City = "Udupi", State = "Karnataka" };
        _zoneAdminA = User("zone-a-admin@example.test", UserRole.ZoneAdmin, _zoneA.Id);
        _zoneAdminB = User("zone-b-admin@example.test", UserRole.ZoneAdmin, _zoneB.Id);
        _customer1 = User("customer-one@example.test", UserRole.EndUser, _zoneA.Id);
        _customer2 = User("customer-two@example.test", UserRole.EndUser, _zoneB.Id);
        _enterpriseAdmin = User("enterprise-admin@example.test", UserRole.EnterpriseAdmin, null);
        _meterA = MeterFor("METER-ZONE-A", _zoneA, _customer1);
        _meterB = MeterFor("METER-ZONE-B", _zoneB, _customer2);
        _billA = BillFor(_meterA);
        _billB = BillFor(_meterB);

        db.AddRange(_zoneA, _zoneB, _zoneAdminA, _zoneAdminB, _customer1, _customer2, _enterpriseAdmin, _meterA, _meterB, _billA, _billB);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task MissingTokenReturns401()
    {
        var response = await _client.GetAsync("/api/meters");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MalformedTokenReturns401()
    {
        var response = await GetWithTokenAsync("/api/meters", "not-a-valid-jwt");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredTokenReturns401()
    {
        var token = CreateRawToken(_zoneAdminA, _zoneAdminA.Role.ToString(), SigningKey,
            DateTime.UtcNow.AddMinutes(-10), DateTime.UtcNow.AddMinutes(-5));
        var response = await GetWithTokenAsync("/api/meters", token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TokenSignedWithDifferentKeyReturns401()
    {
        var token = CreateRawToken(_zoneAdminA, _zoneAdminA.Role.ToString(), "a-different-signing-key-that-is-long-enough",
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10));
        var response = await GetWithTokenAsync("/api/meters", token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task EndUserCannotListZones()
    {
        var response = await GetWithTokenAsync("/api/zones", await IssueTokenAsync(_customer1));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ZoneAdminCannotReadAuditLogsOrCreateZone()
    {
        var token = await IssueTokenAsync(_zoneAdminA);
        var auditResponse = await GetWithTokenAsync("/api/audit-logs", token);
        var createResponse = await SendWithTokenAsync(HttpMethod.Post, "/api/zones", token,
            new { code = "BLOCKED", name = "Blocked Zone", city = "Mangaluru", state = "Karnataka", isActive = true });

        Assert.Equal(HttpStatusCode.Forbidden, auditResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, createResponse.StatusCode);
    }

    [Fact]
    public async Task ZoneAdminCannotReadAnotherZonesMeter()
    {
        var response = await GetWithTokenAsync($"/api/meters/{_meterB.Id}", await IssueTokenAsync(_zoneAdminA));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ZoneAdminMeterListContainsOnlyAssignedZone()
    {
        var response = await GetWithTokenAsync("/api/meters", await IssueTokenAsync(_zoneAdminA));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var meters = await response.Content.ReadFromJsonAsync<List<JsonElement>>();
        var meter = Assert.Single(meters!);
        Assert.Equal(_meterA.Id.ToString(), meter.GetProperty("id").GetString());
        Assert.Equal(_zoneA.Id.ToString(), meter.GetProperty("zoneId").GetString());
    }

    [Fact]
    public async Task ZoneAdminCannotChangeAnotherZonesMeterStatus()
    {
        var response = await SendWithTokenAsync(HttpMethod.Patch, $"/api/meters/{_meterB.Id}/status",
            await IssueTokenAsync(_zoneAdminA), new { status = "Deactivated" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        var unchanged = await db.Meters.SingleAsync(meter => meter.Id == _meterB.Id);
        Assert.Equal("Active", unchanged.Status);
        Assert.Empty(await db.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task CustomerCannotReadAnotherCustomersBillOrBillDetails()
    {
        var token = await IssueTokenAsync(_customer1);
        var billResponse = await GetWithTokenAsync($"/api/bills/{_billB.Id}", token);
        var detailsResponse = await GetWithTokenAsync($"/api/bills/{_billB.Id}/details", token);
        Assert.Equal(HttpStatusCode.NotFound, billResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, detailsResponse.StatusCode);
    }

    [Fact]
    public async Task CustomerCannotReadAnotherCustomersMeterReadings()
    {
        var response = await GetWithTokenAsync($"/api/meters/{_meterB.Id}/readings", await IssueTokenAsync(_customer1));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeactivatedAccountTokenReturns401()
    {
        var token = await IssueTokenAsync(_customer1);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
            var customer = await db.Users.SingleAsync(user => user.Id == _customer1.Id);
            customer.IsActive = false;
            await db.SaveChangesAsync();
        }

        var response = await GetWithTokenAsync("/api/bills", token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TokenRoleThatDiffersFromStoredRoleReturns401()
    {
        var forgedIdentity = new AppUser
        {
            Id = _customer1.Id,
            Role = UserRole.EnterpriseAdmin,
            TokenVersion = _customer1.TokenVersion
        };
        var token = await IssueTokenAsync(forgedIdentity);
        var response = await GetWithTokenAsync("/api/zones", token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task EnterpriseAdminCannotCreateCustomer()
    {
        var response = await SendWithTokenAsync(HttpMethod.Post, "/api/zone-customers",
            await IssueTokenAsync(_enterpriseAdmin), new { fullName = "Blocked Customer", email = "blocked@example.test" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        Assert.False(await db.Users.AnyAsync(user => user.Email == "blocked@example.test"));
    }

    [Fact]
    public async Task ZoneClaimThatDiffersFromStoredAssignmentReturns401()
    {
        var forgedIdentity = new AppUser
        {
            Id = _zoneAdminA.Id,
            Role = UserRole.ZoneAdmin,
            ZoneId = _zoneB.Id,
            TokenVersion = _zoneAdminA.TokenVersion
        };
        var token = await IssueTokenAsync(forgedIdentity);
        var response = await GetWithTokenAsync("/api/meters", token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<string> IssueTokenAsync(AppUser user)
    {
        using var scope = _factory.Services.CreateScope();
        var tokenService = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        return tokenService.CreateToken(user).AccessToken;
    }

    private Task<HttpResponseMessage> GetWithTokenAsync(string path, string token) =>
        SendWithTokenAsync(HttpMethod.Get, path, token);

    private async Task<HttpResponseMessage> SendWithTokenAsync(HttpMethod method, string path, string token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private static string CreateRawToken(AppUser user, string role, string key, DateTime notBefore, DateTime expires)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Role, role),
            new("token_version", user.TokenVersion.ToString())
        };
        if (user.ZoneId is Guid zoneId) claims.Add(new Claim("zone_id", zoneId.ToString()));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            NotBefore = notBefore,
            Expires = expires,
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private static AppUser User(string email, UserRole role, Guid? zoneId) => new()
    {
        FullName = email,
        Email = email,
        Role = role,
        ZoneId = zoneId
    };

    private static Meter MeterFor(string serial, Zone zone, AppUser owner) => new()
    {
        SerialNumber = serial,
        ZoneId = zone.Id,
        Zone = zone,
        OwnerId = owner.Id,
        Owner = owner,
        Address = "1 Test Road",
        InstalledOn = DateOnly.FromDateTime(DateTime.UtcNow)
    };

    private static Bill BillFor(Meter meter) => new()
    {
        MeterId = meter.Id,
        Meter = meter,
        PeriodStart = new DateOnly(2026, 1, 1),
        PeriodEnd = new DateOnly(2026, 1, 31),
        DueDate = new DateOnly(2026, 2, 15),
        AmountInr = 1200m,
        Status = "Pending"
    };

    private sealed class ApiFactory : WebApplicationFactory<MDMSApi::Program>
    {
        private readonly string _databaseName = $"mdms-tests-{Guid.NewGuid():N}";

        public ApiFactory()
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__MDMS", "Host=localhost;Database=mdms_tests;Username=test;Password=test");
            Environment.SetEnvironmentVariable("Jwt__SigningKey", SigningKey);
            Environment.SetEnvironmentVariable("Jwt__Issuer", Issuer);
            Environment.SetEnvironmentVariable("Jwt__Audience", Audience);
            Environment.SetEnvironmentVariable("Jwt__ExpiryMinutes", "60");
            Environment.SetEnvironmentVariable("PasswordReset__ResetPageUrl", "https://localhost/Auth/ResetPassword");
            Environment.SetEnvironmentVariable("SampleData__Enabled", "false");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MDMS"] = "Host=localhost;Database=mdms_tests;Username=test;Password=test",
                ["Jwt:SigningKey"] = SigningKey,
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
                ["Jwt:ExpiryMinutes"] = "60",
                ["PasswordReset:ResetPageUrl"] = "https://localhost/Auth/ResetPassword",
                ["SampleData:Enabled"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<MdmsDbContext>>();
                foreach (var descriptor in services.Where(descriptor => descriptor.ServiceType.IsGenericType
                    && descriptor.ServiceType.GetGenericTypeDefinition().Name.StartsWith("IDbContextOptionsConfiguration", StringComparison.Ordinal)).ToArray())
                {
                    services.Remove(descriptor);
                }
                services.AddDbContext<MdmsDbContext>(options => options.UseInMemoryDatabase(_databaseName));
            });
        }
    }
}

