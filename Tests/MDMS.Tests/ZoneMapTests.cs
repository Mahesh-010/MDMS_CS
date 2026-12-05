using System.Security.Claims;
using MDMS.API.Controllers;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Tests;

public sealed class ZoneMapTests
{
    [Fact]
    public async Task MapIncludesOnlyMappableActiveZonesAndCurrentMonthActivity()
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new MdmsDbContext(options);
        var now = DateTimeOffset.UtcNow;
        var zone = new Zone
        {
            Code = "MNG-CENTRAL",
            Name = "Mangalore",
            City = "Mangalore",
            State = "Karnataka",
            Latitude = 12.9141,
            Longitude = 74.8560
        };
        var noCoordinates = new Zone
        {
            Code = "NO-COORDS",
            Name = "No coordinates",
            City = "Mangalore",
            State = "Karnataka"
        };
        var inactiveZone = new Zone
        {
            Code = "INACTIVE",
            Name = "Inactive",
            City = "Udupi",
            State = "Karnataka",
            Latitude = 13.3409,
            Longitude = 74.7421,
            IsActive = false
        };
        var customer = new AppUser
        {
            FullName = "Customer",
            Email = "customer@example.in",
            Role = UserRole.EndUser,
            IsActive = true
        };
        var meter = new Meter
        {
            SerialNumber = "MNG-MAP-001",
            OwnerId = customer.Id,
            Owner = customer,
            ZoneId = zone.Id,
            Zone = zone,
            Address = "Mangalore",
            InstalledOn = DateOnly.FromDateTime(now.UtcDateTime)
        };
        customer.Meters.Add(meter);
        zone.Meters.Add(meter);
        dbContext.Zones.AddRange(zone, noCoordinates, inactiveZone);
        dbContext.Users.Add(customer);
        dbContext.Meters.Add(meter);
        dbContext.MeterReadings.AddRange(
            new MeterReading
            {
                MeterId = meter.Id,
                Meter = meter,
                ReadAtUtc = now.AddDays(-1),
                ConsumptionKwh = 12.5m
            },
            new MeterReading
            {
                MeterId = meter.Id,
                Meter = meter,
                ReadAtUtc = now.AddHours(1),
                ConsumptionKwh = 50m
            });
        dbContext.Alerts.AddRange(
            new MeterAlert
            {
                ZoneId = zone.Id,
                Severity = "Critical",
                Status = "Open",
                Title = "Open critical alert"
            },
            new MeterAlert
            {
                ZoneId = zone.Id,
                Severity = "Critical",
                Status = "Resolved",
                Title = "Resolved critical alert"
            });
        await dbContext.SaveChangesAsync();

        var controller = new ZonesController(dbContext);
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, nameof(UserRole.EnterpriseAdmin))],
            "test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };

        var result = await controller.GetMapMarkers(CancellationToken.None);

        var markers = Assert.IsType<OkObjectResult>(result.Result).Value
            as IReadOnlyList<ZoneMapMarker>;
        var marker = Assert.Single(markers!);
        Assert.Equal(zone.Id, marker.Id);
        Assert.Equal(12.9141, marker.Latitude);
        Assert.Equal(74.8560, marker.Longitude);
        Assert.Equal(1, marker.CustomerCount);
        Assert.Equal(12.5m, marker.MonthlyConsumptionKwh);
        Assert.Equal(1, marker.CriticalAlertCount);
    }
}
