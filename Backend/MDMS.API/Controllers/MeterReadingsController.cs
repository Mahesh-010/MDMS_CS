using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/meters/{meterId:guid}/readings")]
[Authorize]
public sealed class MeterReadingsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet("series")]
    public async Task<ActionResult<ReadingSeriesResponse>> GetSeries(
        Guid meterId, [FromQuery] string period = "month", [FromQuery] DateOnly? anchor = null,
        CancellationToken cancellationToken = default)
    {
        period = period.ToLowerInvariant();
        if (period is not ("day" or "week" or "month" or "year"))
            return BadRequest(new { message = "Period must be day, week, month, or year." });
        if (!await ApplyUserScope(dbContext.Meters.AsNoTracking()).AnyAsync(meter => meter.Id == meterId, cancellationToken))
            return NotFound();

        var selected = anchor ?? DateOnly.FromDateTime(DateTime.UtcNow);
        (DateTimeOffset start, DateTimeOffset end, int buckets) Range(DateOnly date)
        {
            DateOnly begin = period switch
            {
                "day" => date,
                "week" => date.AddDays(-(((int)date.DayOfWeek + 6) % 7)),
                "month" => new DateOnly(date.Year, date.Month, 1),
                _ => new DateOnly(date.Year, 1, 1)
            };
            var next = period switch { "day" => begin.AddDays(1), "week" => begin.AddDays(7), "month" => begin.AddMonths(1), _ => begin.AddYears(1) };
            var count = period switch { "day" => 24, "week" => 7, "month" => DateTime.DaysInMonth(begin.Year, begin.Month), _ => 12 };
            return (new DateTimeOffset(begin.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)), new DateTimeOffset(next.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)), count);
        }
        var currentRange = Range(selected);
        var previousAnchor = period switch { "day" => selected.AddDays(-1), "week" => selected.AddDays(-7), "month" => selected.AddMonths(-1), _ => selected.AddYears(-1) };
        var previousRange = Range(previousAnchor);
        var startUtc = currentRange.start < previousRange.start ? currentRange.start : previousRange.start;
        var endUtc = currentRange.end > previousRange.end ? currentRange.end : previousRange.end;
        var values = await dbContext.MeterReadings.AsNoTracking()
            .Where(reading => reading.MeterId == meterId && reading.ReadAtUtc >= startUtc && reading.ReadAtUtc < endUtc)
            .GroupBy(reading => new
            {
                reading.ReadAtUtc.Year,
                reading.ReadAtUtc.Month,
                reading.ReadAtUtc.Day,
                reading.ReadAtUtc.Hour
            })
            .Select(group => new
            {
                group.Key.Year,
                group.Key.Month,
                group.Key.Day,
                group.Key.Hour,
                ConsumptionKwh = group.Sum(reading => reading.ConsumptionKwh)
            })
            .ToListAsync(cancellationToken);
        decimal[] Aggregate((DateTimeOffset start, DateTimeOffset end, int buckets) range)
        {
            var result = new decimal[range.buckets];
            foreach (var reading in values)
            {
                var date = new DateOnly(reading.Year, reading.Month, reading.Day);
                var readAt = new DateTimeOffset(date.ToDateTime(new TimeOnly(reading.Hour, 0), DateTimeKind.Utc));
                if (readAt < range.start || readAt >= range.end) continue;
                var index = period switch
                {
                    "day" => reading.Hour,
                    "week" => (date.DayNumber - DateOnly.FromDateTime(range.start.UtcDateTime).DayNumber),
                    "month" => date.Day - 1,
                    _ => date.Month - 1
                };
                if (index >= 0 && index < result.Length) result[index] += reading.ConsumptionKwh;
            }
            return result;
        }
        var labels = period switch
        {
            "day" => Enumerable.Range(0, 24).Select(hour => $"{hour:00}:00").ToArray(),
            "week" => Enumerable.Range(0, 7).Select(offset => currentRange.start.AddDays(offset).ToString("ddd")).ToArray(),
            "month" => Enumerable.Range(1, currentRange.buckets).Select(day => day.ToString()).ToArray(),
            _ => Enumerable.Range(1, 12).Select(month => new DateOnly(selected.Year, month, 1).ToString("MMM")).ToArray()
        };
        return Ok(new ReadingSeriesResponse(period, selected, labels, Aggregate(currentRange), Aggregate(previousRange)));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<MeterReadingResponse>>> GetReadings(
        Guid meterId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        if (from is not null && to is not null && from >= to)
        {
            return BadRequest(new { message = "The from timestamp must be earlier than the to timestamp." });
        }

        var meterQuery = ApplyUserScope(dbContext.Meters.AsNoTracking())
            .Where(meter => meter.Id == meterId);
        if (!await meterQuery.AnyAsync(cancellationToken))
        {
            return NotFound();
        }

        var query = dbContext.MeterReadings
            .AsNoTracking()
            .Where(reading => reading.MeterId == meterId);
        if (from is not null)
        {
            query = query.Where(reading => reading.ReadAtUtc >= from.Value);
        }

        if (to is not null)
        {
            query = query.Where(reading => reading.ReadAtUtc < to.Value);
        }

        var readings = await query
            .OrderByDescending(reading => reading.ReadAtUtc)
            .Take(1000)
            .Select(reading => new MeterReadingResponse(
                reading.Id,
                reading.MeterId,
                reading.ReadAtUtc,
                reading.ReadingValue,
                reading.ConsumptionKwh,
                reading.Notes))
            .ToListAsync(cancellationToken);

        return Ok(readings);
    }

    private IQueryable<Meter> ApplyUserScope(IQueryable<Meter> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return query;
        }

        if (User.IsInRole(nameof(UserRole.ZoneAdmin))
            && Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId))
        {
            return query.Where(meter => meter.ZoneId == zoneId
                && dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive));
        }

        if (User.IsInRole(nameof(UserRole.EndUser))
            && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return query.Where(meter => meter.OwnerId == userId);
        }

        return query.Where(_ => false);
    }
}

public sealed record MeterReadingResponse(
    Guid Id,
    Guid MeterId,
    DateTimeOffset ReadAtUtc,
    decimal ReadingValue,
    decimal ConsumptionKwh,
    string Notes);

public sealed record ReadingSeriesResponse(string Period, DateOnly Anchor, IReadOnlyList<string> Labels, IReadOnlyList<decimal> Current, IReadOnlyList<decimal> Previous);
