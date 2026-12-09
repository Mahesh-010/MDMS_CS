using System.Security.Claims;
using MDMS.API.Controllers;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.Tests;

public sealed class ReportPeriodTests
{
    [Theory]
    [InlineData("day", 7)]
    [InlineData("week", 12)]
    public async Task ZoneComparisonReturnsBucketsForSelectedPeriod(string period, int expectedBucketCount)
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var dbContext = new MdmsDbContext(options);
        var controller = new ReportsController(dbContext);
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, nameof(UserRole.EnterpriseAdmin))],
            "test");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };

        var result = await controller.GetZoneComparison(
            period,
            DateOnly.FromDateTime(DateTime.UtcNow),
            CancellationToken.None);

        var comparison = Assert.IsType<OkObjectResult>(result.Result).Value as ZoneComparisonResponse;
        Assert.NotNull(comparison);
        Assert.Equal(expectedBucketCount, comparison.Labels.Count);
        Assert.Empty(comparison.Series);
    }
}
