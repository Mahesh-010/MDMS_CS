using System.Security.Claims;
using MDMS.API.Controllers;
using MDMS.API.Services;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Tests;

public sealed class ZoneCustomerProvisioningTests
{
    [Fact]
    public async Task ZoneAdminCreatesSetupPendingCustomerInAssignedZone()
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new MdmsDbContext(options);
        var zone = new Zone { Code = "ZONE-1", Name = "Zone 1", City = "Mangaluru", State = "Karnataka" };
        dbContext.Zones.Add(zone);
        await dbContext.SaveChangesAsync();

        var passwordHashService = new FakePasswordHashService();
        var passwordResetService = new FakePasswordResetService();
        var controller = CreateController(
            dbContext,
            passwordHashService,
            passwordResetService,
            UserRole.ZoneAdmin,
            zone.Id);

        var result = await controller.CreateCustomer(
            new CreateZoneCustomerRequest
            {
                FullName = "  New Customer ",
                Email = " CUSTOMER@example.in "
            },
            CancellationToken.None);

        var created = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        var customer = Assert.Single(await dbContext.Users.ToListAsync());
        Assert.Equal("New Customer", customer.FullName);
        Assert.Equal("customer@example.in", customer.Email);
        Assert.Equal(UserRole.EndUser, customer.Role);
        Assert.Equal(zone.Id, customer.ZoneId);
        Assert.True(customer.IsSetupPending);
        Assert.StartsWith("hashed:", customer.PasswordHash);
        Assert.Equal(customer.Id, passwordResetService.SetupUserId);
        Assert.Single(await dbContext.AuditLogs.ToListAsync());
        Assert.NotEqual(customer.PasswordHash, created.Value);
    }

    [Fact]
    public async Task EnterpriseAdminCannotCreateCustomerThroughZoneProvisioningRoute()
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new MdmsDbContext(options);
        var controller = CreateController(
            dbContext,
            new FakePasswordHashService(),
            new FakePasswordResetService(),
            UserRole.EnterpriseAdmin,
            Guid.NewGuid());

        var result = await controller.CreateCustomer(
            new CreateZoneCustomerRequest
            {
                FullName = "New Customer",
                Email = "customer@example.in"
            },
            CancellationToken.None);

        Assert.IsType<ForbidResult>(result.Result);
        Assert.Empty(await dbContext.Users.ToListAsync());
    }

    [Fact]
    public async Task ZoneAdminCanUpdateCustomerNameWithinAssignedZone()
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new MdmsDbContext(options);
        var zone = new Zone { Code = "ZONE-1", Name = "Zone 1", City = "Mangaluru", State = "Karnataka" };
        var customer = new AppUser
        {
            FullName = "Old Name",
            Email = "customer@example.in",
            Role = UserRole.EndUser,
            ZoneId = zone.Id
        };
        dbContext.Zones.Add(zone);
        dbContext.Users.Add(customer);
        await dbContext.SaveChangesAsync();
        var controller = CreateController(
            dbContext,
            new FakePasswordHashService(),
            new FakePasswordResetService(),
            UserRole.ZoneAdmin,
            zone.Id);

        var result = await controller.UpdateCustomer(
            customer.Id,
            new UpdateZoneCustomerRequest { FullName = "  Updated Name " },
            CancellationToken.None);

        var updated = Assert.IsType<OkObjectResult>(result.Result).Value as ZoneCustomerResponse;
        Assert.NotNull(updated);
        Assert.Equal("Updated Name", updated.FullName);
        Assert.Equal("customer@example.in", updated.Email);
        Assert.Equal("Updated Name", (await dbContext.Users.SingleAsync()).FullName);
        var audit = Assert.Single(await dbContext.AuditLogs.ToListAsync());
        Assert.Equal("Update", audit.Action);
    }

    [Fact]
    public async Task ZoneAdminCannotUpdateCustomerOutsideAssignedZone()
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new MdmsDbContext(options);
        var customer = new AppUser
        {
            FullName = "Other Zone Customer",
            Email = "other@example.in",
            Role = UserRole.EndUser,
            ZoneId = Guid.NewGuid()
        };
        dbContext.Users.Add(customer);
        await dbContext.SaveChangesAsync();
        var controller = CreateController(
            dbContext,
            new FakePasswordHashService(),
            new FakePasswordResetService(),
            UserRole.ZoneAdmin,
            Guid.NewGuid());

        var result = await controller.UpdateCustomer(
            customer.Id,
            new UpdateZoneCustomerRequest { FullName = "Unauthorized update" },
            CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Equal("Other Zone Customer", (await dbContext.Users.SingleAsync()).FullName);
        Assert.Empty(await dbContext.AuditLogs.ToListAsync());
    }

    private static ZoneCustomersController CreateController(
        MdmsDbContext dbContext,
        IPasswordHashService passwordHashService,
        IPasswordResetService passwordResetService,
        UserRole role,
        Guid zoneId)
    {
        var controller = new ZoneCustomersController(dbContext, passwordHashService, passwordResetService);
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(ClaimTypes.Role, role.ToString()),
            new Claim("zone_id", zoneId.ToString())
        ], "test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };
        return controller;
    }

    private sealed class FakePasswordHashService : IPasswordHashService
    {
        public string HashPassword(AppUser user, string password) => $"hashed:{password}";

        public bool VerifyPassword(AppUser user, string passwordHash, string password) =>
            passwordHash == $"hashed:{password}";
    }

    private sealed class FakePasswordResetService : IPasswordResetService
    {
        public Guid? SetupUserId { get; private set; }

        public Task RequestAsync(string email, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SendAccountSetupAsync(Guid userId, CancellationToken cancellationToken)
        {
            SetupUserId = userId;
            return Task.CompletedTask;
        }

        public Task<PasswordResetOutcome> ResetAsync(
            string email,
            string token,
            string newPassword,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PasswordResetOutcome(true));
    }
}
