using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize(Roles = "ZoneAdmin,EnterpriseAdmin")]
public sealed class ReportsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet("summary")]
    public async Task<ActionResult<ReportSummaryResponse>> GetSummary(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var periodStart = from ?? today.AddDays(-29);
        var periodEnd = to ?? today;
        if (periodStart > periodEnd
            || periodEnd > today
            || periodEnd.DayNumber - periodStart.DayNumber > 365)
        {
            return BadRequest(new { message = "Choose a valid date range no later than today and no longer than 366 days." });
        }

        var meters = ApplyZoneScope(dbContext.Meters.AsNoTracking());
        var meterIds = meters.Select(meter => meter.Id);
        var startUtc = new DateTimeOffset(periodStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var endUtc = new DateTimeOffset(periodEnd.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var readings = dbContext.MeterReadings
            .AsNoTracking()
            .Where(reading =>
                meterIds.Contains(reading.MeterId)
                && reading.ReadAtUtc >= startUtc
                && reading.ReadAtUtc < endUtc);

        var response = new ReportSummaryResponse(
            await meters.CountAsync(cancellationToken),
            await meters.CountAsync(meter => meter.Status == "Active", cancellationToken),
            await meters.Select(meter => meter.OwnerId).Distinct().CountAsync(cancellationToken),
            await readings.CountAsync(cancellationToken),
            await readings.Select(reading => (decimal?)reading.ConsumptionKwh).SumAsync(cancellationToken) ?? 0m,
            await dbContext.Bills.AsNoTracking()
                .Where(bill => meterIds.Contains(bill.MeterId)
                    && bill.Status != "Paid"
                    && bill.DueDate <= periodEnd)
                .Select(bill => (decimal?)bill.AmountInr)
                .SumAsync(cancellationToken) ?? 0m,
            await ApplyZoneScope(dbContext.Alerts.AsNoTracking())
                .CountAsync(alert => alert.Status != "Resolved", cancellationToken),
            periodStart,
            periodEnd);

        return Ok(response);
    }

    private IQueryable<Meter> ApplyZoneScope(IQueryable<Meter> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return query;
        }

        return Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            ? query.Where(meter => meter.ZoneId == zoneId
                && dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive))
            : query.Where(_ => false);
    }

    private IQueryable<MeterAlert> ApplyZoneScope(IQueryable<MeterAlert> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return query;
        }

        return Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            ? query.Where(alert => alert.Meter != null
                && alert.Meter.ZoneId == zoneId
                && dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive))
            : query.Where(_ => false);
    }
}

public sealed record ReportSummaryResponse(
    int MeterCount,
    int ActiveMeterCount,
    int CustomerCount,
    int ReadingCount,
    decimal ConsumptionKwh,
    decimal UnpaidAmountInr,
    int OpenAlertCount,
    DateOnly From,
    DateOnly To);
