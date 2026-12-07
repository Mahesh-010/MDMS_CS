extern alias MDMSApi;

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MDMS.API.Services;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MDMS.Tests;

[Collection("API integration")]
public sealed class ImportWorkflowIntegrationTests : IAsyncLifetime
{
    private readonly ImportApiFactory _factory = new();
    private HttpClient _client = null!;
    private Guid _zoneId;
    private Guid _zoneAdminId;
    private string _zoneAdminToken = "";

    public async Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        await db.Database.EnsureCreatedAsync();
        var zone = new Zone { Code = "IMP-TEST", Name = "Import Test Zone", City = "Test City", State = "Test State" };
        db.Zones.Add(zone);
        await db.SaveChangesAsync();
        _zoneId = zone.Id;

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var roleName = UserRole.ZoneAdmin.ToString();
        if (!await roles.RoleExistsAsync(roleName))
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(roleName))).Succeeded);
        var customerRoleName = UserRole.EndUser.ToString();
        if (!await roles.RoleExistsAsync(customerRoleName))
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(customerRoleName))).Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var admin = new AppUser { FullName = "Import Zone Admin", Email = "zone-admin@imports.test", UserName = "zone-admin@imports.test", Role = UserRole.ZoneAdmin, ZoneId = zone.Id };
        Assert.True((await users.CreateAsync(admin, "Import-admin-123!" )).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, roleName)).Succeeded);
        _zoneAdminId = admin.Id;
        _zoneAdminToken = scope.ServiceProvider.GetRequiredService<IJwtTokenService>().CreateToken(admin).AccessToken;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task CustomerImportReportsInvalidAndDuplicateRowsAndPersistsHistoryAndErrorCsv()
    {
        var csv = "FullName,Email\r\nValid Customer,valid-customer@imports.test\r\nBad Email,not-an-email\r\nFirst Duplicate,duplicate@imports.test\r\nSecond Duplicate,DUPLICATE@imports.test\r\n";
        using var previewResponse = await PostCsvAsync("api/imports/customers/preview", csv);
        Assert.Equal(HttpStatusCode.OK, previewResponse.StatusCode);
        using var previewJson = JsonDocument.Parse(await previewResponse.Content.ReadAsStringAsync());
        var root = previewJson.RootElement;
        var previewId = root.GetProperty("previewId").GetGuid();
        Assert.Equal(4, root.GetProperty("totalRows").GetInt32());
        Assert.Equal(2, root.GetProperty("validRows").GetInt32());
        Assert.Equal(2, root.GetProperty("invalidRows").GetInt32());

        using var errors = await SendAuthorizedAsync(HttpMethod.Get, $"api/imports/{previewId:D}/errors.csv");
        Assert.Equal(HttpStatusCode.OK, errors.StatusCode);
        var errorCsv = await errors.Content.ReadAsStringAsync();
        Assert.Contains("Email must be a valid address", errorCsv);
        Assert.Contains("Email is duplicated in this file", errorCsv);

        await using var scope = _factory.Services.CreateAsyncScope();
        var job = await scope.ServiceProvider.GetRequiredService<MdmsDbContext>().ImportJobs.SingleAsync(item => item.Id == previewId);
        Assert.Equal("Customers", job.EntityType);
        Assert.Equal("Previewed", job.Status);
        Assert.Equal(4, job.TotalRows);
        Assert.Equal(2, job.ErrorRows);
        Assert.Equal(_zoneAdminId, job.UserId);
        Assert.Equal(_zoneId, job.ZoneId);
    }

    [Fact]
    public async Task CustomerCommitRevalidatesAllRowsThenRecordsSuccessfulImportHistory()
    {
        const string stalePreviewCsv = "FullName,Email\r\nConflicts Later,late-conflict@imports.test\r\nShould Not Import,second-customer@imports.test\r\n";
        var stalePreviewId = await CreatePreviewAsync("customers", stalePreviewCsv);

        await CreateUserAsync("late-conflict@imports.test", UserRole.EndUser, _zoneId);
        using var rejectedCommit = await PostCsvAsync("api/imports/customers/preview?commit=true&previewId=" + stalePreviewId, stalePreviewCsv);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedCommit.StatusCode);
        using (var result = JsonDocument.Parse(await rejectedCommit.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1, result.RootElement.GetProperty("invalidRows").GetInt32());
            Assert.Contains("already exists", result.RootElement.GetProperty("rows")[0].GetProperty("errors")[0].GetString());
        }
        await using (var checkScope = _factory.Services.CreateAsyncScope())
        {
            var db = checkScope.ServiceProvider.GetRequiredService<MdmsDbContext>();
            Assert.False(await db.Users.AnyAsync(user => user.Email == "second-customer@imports.test"));
            var staleJob = await db.ImportJobs.SingleAsync(job => job.Id == stalePreviewId);
            Assert.Equal("Previewed", staleJob.Status);
            Assert.Equal(1, staleJob.ErrorRows);
        }

        const string validCsv = "FullName,Email\r\nImported Customer,imported-customer@imports.test\r\n";
        var previewId = await CreatePreviewAsync("customers", validCsv);
        using var commit = await PostCsvAsync($"api/imports/customers/preview?commit=true&previewId={previewId:D}", validCsv);
        Assert.True(commit.StatusCode == HttpStatusCode.OK, await commit.Content.ReadAsStringAsync());
        using (var result = JsonDocument.Parse(await commit.Content.ReadAsStringAsync()))
        {
            Assert.True(result.RootElement.GetProperty("committed").GetBoolean());
            Assert.Equal(1, result.RootElement.GetProperty("validRows").GetInt32());
        }
        await using var scope = _factory.Services.CreateAsyncScope();
        var dbAfter = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        var imported = await dbAfter.Users.SingleAsync(user => user.Email == "imported-customer@imports.test");
        Assert.Equal(UserRole.EndUser, imported.Role);
        Assert.Equal(_zoneId, imported.ZoneId);
        Assert.True(imported.IsSetupPending);
        Assert.True(await scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>().IsInRoleAsync(imported, UserRole.EndUser.ToString()));
        var history = await dbAfter.ImportJobs.SingleAsync(job => job.Id == previewId);
        Assert.Equal("Completed", history.Status);
        Assert.Equal(1, history.ImportedRows);
        Assert.Equal(0, history.ErrorRows);
        Assert.Contains(await dbAfter.AuditLogs.Where(log => log.Action == "ImportCommit").Select(log => log.EntityType).ToListAsync(), type => type == nameof(AppUser));
    }

    [Fact]
    public async Task MeterImportRejectsDuplicateAndInvalidRowsThenRevalidatesBeforeAtomicCommit()
    {
        var owner = await CreateUserAsync("meter-owner@imports.test", UserRole.EndUser, _zoneId);
        var csv = "serialNumber,ownerEmail,address,tariffCategory,installedOn,status\r\nMT-DUP-001,meter-owner@imports.test,1 Main Street,Residential,2026-01-15,Active\r\nMT-DUP-001,meter-owner@imports.test,2 Main Street,Residential,2026-01-15,Active\r\nMT-BAD-001,missing@imports.test,3 Main Street,Unknown,2099-01-01,Active\r\n";
        using var preview = await PostCsvAsync("api/imports/meters/preview", csv);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        using var previewJson = JsonDocument.Parse(await preview.Content.ReadAsStringAsync());
        var root = previewJson.RootElement;
        var previewId = root.GetProperty("previewId").GetGuid();
        Assert.Equal(3, root.GetProperty("totalRows").GetInt32());
        Assert.Equal(1, root.GetProperty("validRows").GetInt32());
        Assert.Equal(2, root.GetProperty("invalidRows").GetInt32());

        using var errorReport = await SendAuthorizedAsync(HttpMethod.Get, $"api/imports/{previewId:D}/errors.csv");
        Assert.Equal(HttpStatusCode.OK, errorReport.StatusCode);
        var errors = await errorReport.Content.ReadAsStringAsync();
        Assert.Contains("serialNumber is duplicated", errors);
        Assert.Contains("ownerEmail does not match an existing account", errors);
        Assert.Contains("tariffCategory must be", errors);
        Assert.Contains("installedOn cannot be in the future", errors);

        const string twoMetersCsv = "serialNumber,ownerEmail,address,tariffCategory,installedOn,status\r\nMT-ROLLBACK-001,meter-owner@imports.test,1 Main Street,Residential,2026-01-15,Active\r\nMT-ROLLBACK-002,meter-owner@imports.test,2 Main Street,Commercial,2026-01-16,Pending\r\n";
        var stalePreviewId = await CreatePreviewAsync("meters", twoMetersCsv);
        await SetActiveAsync(owner.Id, false);
        using var blockedCommit = await PostCsvAsync($"api/imports/meters/preview?commit=true&previewId={stalePreviewId:D}", twoMetersCsv);
        Assert.Equal(HttpStatusCode.BadRequest, blockedCommit.StatusCode);
        using (var result = JsonDocument.Parse(await blockedCommit.Content.ReadAsStringAsync()))
            Assert.Equal(2, result.RootElement.GetProperty("invalidRows").GetInt32());
        await using (var checkScope = _factory.Services.CreateAsyncScope())
        {
            var db = checkScope.ServiceProvider.GetRequiredService<MdmsDbContext>();
            Assert.False(await db.Meters.AnyAsync(meter => meter.SerialNumber.StartsWith("MT-ROLLBACK-")));
            var job = await db.ImportJobs.SingleAsync(item => item.Id == stalePreviewId);
            Assert.Equal("Previewed", job.Status);
            Assert.Equal(2, job.ErrorRows);
        }

        await SetActiveAsync(owner.Id, true);
        var validPreviewId = await CreatePreviewAsync("meters", twoMetersCsv);
        using var commit = await PostCsvAsync($"api/imports/meters/preview?commit=true&previewId={validPreviewId:D}", twoMetersCsv);
        Assert.Equal(HttpStatusCode.OK, commit.StatusCode);
        using (var result = JsonDocument.Parse(await commit.Content.ReadAsStringAsync()))
            Assert.True(result.RootElement.GetProperty("committed").GetBoolean());
        await using var finalScope = _factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        var meters = await finalDb.Meters.Where(meter => meter.SerialNumber.StartsWith("MT-ROLLBACK-")).ToListAsync();
        Assert.Equal(2, meters.Count);
        Assert.All(meters, meter => Assert.Equal(_zoneId, meter.ZoneId));
        var history = await finalDb.ImportJobs.SingleAsync(job => job.Id == validPreviewId);
        Assert.Equal("Completed", history.Status);
        Assert.Equal(2, history.ImportedRows);
        Assert.Contains(await finalDb.AuditLogs.Where(log => log.Action == "ImportCommit").Select(log => log.EntityType).ToListAsync(), type => type == nameof(Meter));
    }

    [Fact]
    public async Task CustomerImportRollsBackPartialWritesWhenAUserInsertFails()
    {
        const string csv = "FullName,Email\r\nFirst Customer,first-before-failure@imports.test\r\nSecond Customer,trigger-failure@imports.test\r\n";
        var previewId = await CreatePreviewAsync("customers", csv);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER FailImportedCustomer BEFORE INSERT ON "Users"
                WHEN NEW."Email" = 'trigger-failure@imports.test'
                BEGIN SELECT RAISE(ABORT, 'forced import failure'); END;
                """);
        }

        using var failedCommit = await PostCsvAsync($"api/imports/customers/preview?commit=true&previewId={previewId:D}", csv);
        Assert.Equal(HttpStatusCode.InternalServerError, failedCommit.StatusCode);

        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        Assert.False(await verifyDb.Users.AnyAsync(user => user.Email == "first-before-failure@imports.test"));
        Assert.False(await verifyDb.Users.AnyAsync(user => user.Email == "trigger-failure@imports.test"));
        var job = await verifyDb.ImportJobs.SingleAsync(item => item.Id == previewId);
        Assert.Equal("Previewed", job.Status);
        Assert.Equal(0, job.ImportedRows);
        Assert.False(await verifyDb.AuditLogs.AnyAsync(log => log.Action == "ImportCreate" || log.Action == "ImportCommit"));
    }

    [Fact]
    public async Task MeterImportRollsBackRowsAndHistoryWhenDatabaseRejectsABatchRow()
    {
        await CreateUserAsync("meter-rollback-owner@imports.test", UserRole.EndUser, _zoneId);
        const string csv = "serialNumber,ownerEmail,address,tariffCategory,installedOn,status\r\nMT-FAIL-001,meter-rollback-owner@imports.test,1 Main Street,Residential,2026-01-15,Active\r\nMT-FAIL-002,meter-rollback-owner@imports.test,2 Main Street,Commercial,2026-01-16,Pending\r\n";
        var previewId = await CreatePreviewAsync("meters", csv);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER FailImportedMeter BEFORE INSERT ON "Meters"
                WHEN NEW."SerialNumber" = 'MT-FAIL-002'
                BEGIN SELECT RAISE(ABORT, 'forced meter import failure'); END;
                """);
        }

        using var failedCommit = await PostCsvAsync($"api/imports/meters/preview?commit=true&previewId={previewId:D}", csv);
        Assert.Equal(HttpStatusCode.InternalServerError, failedCommit.StatusCode);

        await using var verifyScope = _factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        Assert.False(await verifyDb.Meters.AnyAsync(meter => meter.SerialNumber == "MT-FAIL-001" || meter.SerialNumber == "MT-FAIL-002"));
        var job = await verifyDb.ImportJobs.SingleAsync(item => item.Id == previewId);
        Assert.Equal("Previewed", job.Status);
        Assert.Equal(0, job.ImportedRows);
        Assert.False(await verifyDb.AuditLogs.AnyAsync(log => log.Action == "ImportCommit" && log.EntityType == nameof(Meter)));
    }

    private async Task<Guid> CreatePreviewAsync(string type, string csv)
    {
        using var response = await PostCsvAsync($"api/imports/{type}/preview", csv);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return result.RootElement.GetProperty("previewId").GetGuid();
    }

    private async Task<HttpResponseMessage> PostCsvAsync(string path, string csv)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _zoneAdminToken);
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(content, "file", "import.csv");
        request.Content = form;
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _zoneAdminToken);
        return await _client.SendAsync(request);
    }

    private async Task<AppUser> CreateUserAsync(string email, UserRole role, Guid zoneId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var roleName = role.ToString();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        if (!await roles.RoleExistsAsync(roleName))
            Assert.True((await roles.CreateAsync(new IdentityRole<Guid>(roleName))).Succeeded);
        var user = new AppUser { FullName = email, Email = email, UserName = email, Role = role, ZoneId = zoneId };
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        Assert.True((await users.CreateAsync(user, "Import-user-123!" )).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, roleName)).Succeeded);
        return user;
    }

    private async Task SetActiveAsync(Guid userId, bool isActive)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var user = await scope.ServiceProvider.GetRequiredService<MdmsDbContext>().Users.SingleAsync(item => item.Id == userId);
        user.IsActive = isActive;
        await scope.ServiceProvider.GetRequiredService<MdmsDbContext>().SaveChangesAsync();
    }

    private sealed class ImportApiFactory : WebApplicationFactory<MDMSApi::Program>
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        public FakeEmailSender EmailSender { get; } = new();

        public ImportApiFactory()
        {
            _connection.Open();
            Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Testing");
            Environment.SetEnvironmentVariable("ConnectionStrings__MDMS", "Host=localhost;Database=imports_tests;Username=test;Password=test");
            Environment.SetEnvironmentVariable("PasswordReset__ResetPageUrl", "https://localhost/Auth/ResetPassword");
            Environment.SetEnvironmentVariable("Jwt__SigningKey", "import-workflow-test-signing-key-at-least-32-bytes");
            Environment.SetEnvironmentVariable("Jwt__Issuer", "MDMS.API");
            Environment.SetEnvironmentVariable("Jwt__Audience", "MDMS.Client");
            Environment.SetEnvironmentVariable("Jwt__ExpiryMinutes", "60");
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging => { logging.ClearProviders(); logging.AddConsole(); });
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MDMS"] = "Host=localhost;Database=imports_tests;Username=test;Password=test",
                ["Jwt:SigningKey"] = "import-workflow-test-signing-key-at-least-32-bytes",
                ["Jwt:Issuer"] = "MDMS.API",
                ["Jwt:Audience"] = "MDMS.Client",
                ["Jwt:ExpiryMinutes"] = "60",
                ["PasswordReset:ResetPageUrl"] = "https://localhost/Auth/ResetPassword",
                ["SampleData:Enabled"] = "false"
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<MdmsDbContext>>();
                foreach (var descriptor in services.Where(item => item.ServiceType.IsGenericType
                    && item.ServiceType.GetGenericTypeDefinition().Name.StartsWith("IDbContextOptionsConfiguration", StringComparison.Ordinal)).ToArray())
                    services.Remove(descriptor);
                services.AddDbContext<MdmsDbContext>(options => options.UseSqlite(_connection));
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(EmailSender);
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) _connection.Dispose();
        }
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public ValueTask EnqueuePasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken) => ValueTask.CompletedTask;
        public ValueTask EnqueueAccountSetupAsync(string email, string fullName, string setupUrl, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
