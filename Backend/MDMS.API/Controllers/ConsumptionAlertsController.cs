using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/alerts")]
[Authorize(Roles = "ZoneAdmin,EnterpriseAdmin")]
public sealed class ConsumptionAlertsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpPost("high-consumption/evaluate")]
    public async Task<ActionResult<HighConsumptionEvaluationResponse>> Evaluate(
        [FromBody] EvaluateHighConsumptionRequest request,
        CancellationToken cancellationToken)
    {
        var day = request.Date ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var startUtc = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var endUtc = startUtc.AddDays(1);
        var meters = ApplyZoneScope(dbContext.Meters.AsNoTracking());
        var candidates = await meters
            .Select(meter => new
            {
                meter.Id,
                meter.ZoneId,
                meter.SerialNumber,
                ZoneName = meter.Zone.Name,
                Threshold = dbContext.ZoneSettings.Where(settings => settings.ZoneId == meter.ZoneId)
                    .Select(settings => settings.HighConsumptionKwh).FirstOrDefault(),
                Usage = meter.Readings.Where(reading => reading.ReadAtUtc >= startUtc && reading.ReadAtUtc < endUtc)
                    .Sum(reading => (decimal?)reading.ConsumptionKwh) ?? 0m
            })
            .Where(item => item.Usage >= item.Threshold)
            .ToListAsync(cancellationToken);

        var existingMeterIds = await dbContext.Alerts.AsNoTracking()
            .Where(alert => alert.Type == "HighConsumption" && alert.CreatedAtUtc >= startUtc && alert.CreatedAtUtc < endUtc)
            .Select(alert => alert.MeterId)
            .ToListAsync(cancellationToken);
        var existing = existingMeterIds.ToHashSet();
        var created = 0;
        foreach (var item in candidates.Where(item => !existing.Contains(item.Id)))
        {
            dbContext.Alerts.Add(new MeterAlert
            {
                MeterId = item.Id,
                ZoneId = item.ZoneId,
                Type = "HighConsumption",
                Severity = item.Usage >= item.Threshold * 1.5m ? "Critical" : "Warning",
                Title = "High consumption detected",
                Description = $"Meter {item.SerialNumber} used {item.Usage:N2} kWh on {day:yyyy-MM-dd}; threshold is {item.Threshold:N2} kWh."
            });
            created++;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(new HighConsumptionEvaluationResponse(day, candidates.Count, created));
    }

    private IQueryable<Meter> ApplyZoneScope(IQueryable<Meter> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin))) return query;
        return Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId)
            ? query.Where(meter => meter.ZoneId == zoneId && meter.Zone.IsActive)
            : query.Where(_ => false);
    }
}

/// <summary>Requests high-consumption evaluation for one UTC calendar day.</summary>
public sealed record EvaluateHighConsumptionRequest(DateOnly? Date);

/// <summary>Summarizes a high-consumption alert evaluation.</summary>
public sealed record HighConsumptionEvaluationResponse(DateOnly Date, int MatchingMeters, int AlertsCreated);
