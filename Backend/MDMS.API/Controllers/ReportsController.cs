using System.Globalization;
using System.Security.Claims;
using System.Text;
using MDMS.Application.Common;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize(Roles = "EndUser,ZoneAdmin,EnterpriseAdmin")]
public sealed class ReportsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet("consumption.csv")]
    public async Task<IActionResult> ExportConsumptionCsv([FromQuery] DateOnly from, [FromQuery] DateOnly to,
        [FromQuery] Guid? zoneId, [FromQuery] Guid? meterId, CancellationToken ct)
    {
        var export = await GetExportDataAsync(from, to, zoneId, meterId, ct);
        if (export.Error is not null) return BadRequest(new { message = export.Error });
        if (export.Rows is null) return NotFound();
        var csv = new StringBuilder("Date,Zone,Meter ID,Consumption (kWh)\r\n");
        foreach (var row in export.Rows)
            csv.Append(CsvWriter.Row(row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), row.ZoneName,
                row.MeterSerial, row.ConsumptionKwh.ToString(CultureInfo.InvariantCulture))).Append("\r\n");
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv; charset=utf-8", "consumption-report.csv");
    }

    [HttpGet("consumption.pdf")]
    public async Task<IActionResult> ExportConsumptionPdf([FromQuery] DateOnly from, [FromQuery] DateOnly to,
        [FromQuery] Guid? zoneId, [FromQuery] Guid? meterId, CancellationToken ct)
    {
        var export = await GetExportDataAsync(from, to, zoneId, meterId, ct);
        if (export.Error is not null) return BadRequest(new { message = export.Error });
        if (export.Rows is null) return NotFound();
        var generatedAt = DateTimeOffset.UtcNow;
        var pdf = Document.Create(document => document.Page(page =>
        {
            page.Margin(36);
            page.Header().Column(column =>
            {
                column.Item().Text("MDMS Consumption Report").FontSize(20).Bold();
                column.Item().Text($"Period: {from:dd MMM yyyy} – {to:dd MMM yyyy} · Generated {generatedAt:dd MMM yyyy HH:mm} UTC");
                column.Item().Text(export.Context);
            });
            page.Content().PaddingTop(18).Table(table =>
            {
                table.ColumnsDefinition(columns => { columns.RelativeColumn(1); columns.RelativeColumn(2); columns.RelativeColumn(2); columns.RelativeColumn(1); });
                table.Header(header => { header.Cell().Text("Date").Bold(); header.Cell().Text("Zone").Bold(); header.Cell().Text("Meter").Bold(); header.Cell().Text("kWh").Bold(); });
                foreach (var row in export.Rows)
                {
                    table.Cell().Text(row.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));
                    table.Cell().Text(row.ZoneName);
                    table.Cell().Text(row.MeterSerial);
                    table.Cell().Text(row.ConsumptionKwh.ToString("N3", CultureInfo.InvariantCulture));
                }
            });
        })).GeneratePdf();
        return File(pdf, "application/pdf", "consumption-report.pdf");
    }

    private async Task<ExportResult> GetExportDataAsync(DateOnly from, DateOnly to, Guid? zoneId, Guid? meterId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (from == default || to == default || from > to || to > today || to.DayNumber - from.DayNumber > 364)
            return new ExportResult("Choose a valid date range no later than today and no longer than 365 days.", null, "");
        var meters = ApplyZoneScope(dbContext.Meters.AsNoTracking());
        if (zoneId is Guid selectedZone) meters = meters.Where(meter => meter.ZoneId == selectedZone);
        if (meterId is Guid selectedMeter) meters = meters.Where(meter => meter.Id == selectedMeter);
        var ids = meters.Select(meter => meter.Id);
        if (meterId.HasValue && !await meters.AnyAsync(ct)) return new ExportResult(null, null, "");
        var start = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var readings = await dbContext.MeterReadings.AsNoTracking().Where(reading => ids.Contains(reading.MeterId) && reading.ReadAtUtc >= start && reading.ReadAtUtc < end)
            .Select(reading => new { reading.ReadAtUtc, reading.ConsumptionKwh, reading.Meter.SerialNumber, ZoneName = reading.Meter.Zone.Name })
            .OrderBy(reading => reading.ReadAtUtc).ThenBy(reading => reading.SerialNumber).ToListAsync(ct);
        var context = zoneId is Guid zid ? await dbContext.Zones.Where(zone => zone.Id == zid).Select(zone => zone.Name).SingleOrDefaultAsync(ct) ?? "Selected zone" : "All permitted zones";
        if (meterId.HasValue) context += $" · Meter {readings.FirstOrDefault()?.SerialNumber ?? "selected meter"}";
        return new ExportResult(null, readings.Select(row => new ExportRow(DateOnly.FromDateTime(row.ReadAtUtc.UtcDateTime), row.ZoneName, row.SerialNumber, row.ConsumptionKwh)).ToArray(), context);
    }

    [HttpGet("usage")]
    [ProducesResponseType<IReadOnlyList<UsageMonthResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<UsageMonthResponse>>> GetMonthlyUsage(
        [FromQuery] int months = 12,
        CancellationToken cancellationToken = default)
    {
        if (months is not (6 or 12))
        {
            return BadRequest(new { message = "Choose a usage period of 6 or 12 months." });
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        var firstMonth = currentMonth.AddMonths(1 - months);
        var fromUtc = new DateTimeOffset(firstMonth.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var toUtc = new DateTimeOffset(currentMonth.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var meterIds = ApplyZoneScope(dbContext.Meters.AsNoTracking())
            .Select(meter => meter.Id);
        var totals = await dbContext.MeterReadings
            .AsNoTracking()
            .Where(reading => meterIds.Contains(reading.MeterId)
                && reading.ReadAtUtc >= fromUtc
                && reading.ReadAtUtc < toUtc)
            .GroupBy(reading => new { reading.ReadAtUtc.Year, reading.ReadAtUtc.Month })
            .Select(group => new UsageMonthTotal(
                group.Key.Year,
                group.Key.Month,
                group.Sum(reading => reading.ConsumptionKwh)))
            .ToListAsync(cancellationToken);

        var totalsByMonth = totals.ToDictionary(
            total => new DateOnly(total.Year, total.Month, 1),
            total => total.ConsumptionKwh);
        var result = Enumerable.Range(0, months)
            .Select(offset =>
            {
                var month = firstMonth.AddMonths(offset);
                return new UsageMonthResponse(
                    month,
                    totalsByMonth.GetValueOrDefault(month));
            })
            .ToArray();

        return Ok(result);
    }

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
            || periodEnd.DayNumber - periodStart.DayNumber > 364)
        {
            return BadRequest(new { message = "Choose a valid date range no later than today and no longer than 365 days." });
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

    [HttpGet("trend")]
    [ProducesResponseType<IReadOnlyList<UsageTrendPoint>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<UsageTrendPoint>>> GetUsageTrend(
        [FromQuery] int days = 30,
        [FromQuery] Guid? meterId = null,
        [FromQuery] string? period = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        CancellationToken cancellationToken = default)
    {
        var bucketDays = period?.ToLowerInvariant() switch
        {
            null => days == 7 ? 1 : 7,
            "day" => 1,
            "week" => 7,
            "month" => 30,
            "year" => 365,
            _ => 0
        };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var rangeEnd = to ?? today;
        var defaultDays = period?.ToLowerInvariant() switch { "week" => 84, "month" or "year" => 365, _ => 30 };
        var rangeStart = from ?? rangeEnd.AddDays(1 - (period is null ? days : defaultDays));
        if (bucketDays == 0 || (period is null && days is not (7 or 30 or 90)))
        {
            return BadRequest(new { message = "Choose day, week, month, or year for the trend period." });
        }
        if (rangeStart > rangeEnd || rangeEnd > today || rangeEnd.DayNumber - rangeStart.DayNumber > 364)
        {
            return BadRequest(new { message = "Choose a valid date range no later than today and no longer than 365 days." });
        }

        var meters = ApplyZoneScope(dbContext.Meters.AsNoTracking());
        if (meterId is Guid selectedMeterId)
        {
            meters = meters.Where(meter => meter.Id == selectedMeterId);
            if (!await meters.AnyAsync(cancellationToken))
            {
                return NotFound();
            }
        }

        var meterIds = meters.Select(meter => meter.Id);
        var duration = rangeEnd.DayNumber - rangeStart.DayNumber + 1;
        var previousStart = rangeStart.AddDays(-duration);
        var currentEndExclusive = rangeEnd.AddDays(1);
        var fromUtc = new DateTimeOffset(previousStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var toUtc = new DateTimeOffset(currentEndExclusive.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var readings = await dbContext.MeterReadings
            .AsNoTracking()
            .Where(reading => meterIds.Contains(reading.MeterId)
                && reading.ReadAtUtc >= fromUtc
                && reading.ReadAtUtc < toUtc)
            .Select(reading => new { reading.ReadAtUtc, reading.ConsumptionKwh })
            .ToListAsync(cancellationToken);

        var usageByDate = readings
            .GroupBy(reading => DateOnly.FromDateTime(reading.ReadAtUtc.UtcDateTime))
            .ToDictionary(group => group.Key, group => group.Sum(reading => reading.ConsumptionKwh));
        var bucketSize = period is null ? (days == 7 ? 1 : 7) : bucketDays;
        var trend = new List<UsageTrendPoint>();
        for (var offset = 0; offset < duration; offset += bucketSize)
        {
            var actualBucketDays = Math.Min(bucketSize, duration - offset);
            var currentBucketStart = rangeStart.AddDays(offset);
            var previousBucketStart = previousStart.AddDays(offset);
            var label = bucketSize == 1
                ? currentBucketStart.ToString("dd MMM", CultureInfo.InvariantCulture)
                : bucketSize >= 365
                    ? currentBucketStart.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
                    : $"{currentBucketStart:dd MMM} – {currentBucketStart.AddDays(actualBucketDays - 1):dd MMM}";

            trend.Add(new UsageTrendPoint(
                label,
                currentBucketStart,
                currentBucketStart.AddDays(actualBucketDays - 1),
                SumBucket(currentBucketStart, actualBucketDays, usageByDate),
                SumBucket(previousBucketStart, actualBucketDays, usageByDate)));
        }

        return Ok(trend);
    }

    [HttpGet("zone-comparison")]
    [Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
    public async Task<ActionResult<ZoneComparisonResponse>> GetZoneComparison(
        [FromQuery] string period = "month", [FromQuery] DateOnly? anchor = null, CancellationToken ct = default)
    {
        var selectedPeriod = period.ToLowerInvariant();
        if (selectedPeriod is not ("day" or "week" or "month" or "year"))
            return BadRequest(new { message = "Choose day, week, month, or year." });
        var endDate = anchor ?? DateOnly.FromDateTime(DateTime.UtcNow);
        if (endDate > DateOnly.FromDateTime(DateTime.UtcNow))
            return BadRequest(new { message = "The anchor date cannot be in the future." });

        var labels = new List<string>();
        var bucketStarts = new List<DateOnly>();
        DateOnly startDate;
        DateOnly endExclusive;
        if (selectedPeriod is "day" or "week")
        {
            var bucketSize = selectedPeriod == "day" ? 1 : 7;
            var bucketCount = selectedPeriod == "day" ? 7 : 12;
            startDate = endDate.AddDays(-(bucketSize * bucketCount - 1));
            endExclusive = endDate.AddDays(1);
            for (var date = startDate; date <= endDate; date = date.AddDays(bucketSize))
            {
                bucketStarts.Add(date);
                labels.Add(selectedPeriod == "day"
                    ? date.ToString("dd MMM", CultureInfo.InvariantCulture)
                    : $"{date:dd MMM} – {date.AddDays(6):dd MMM}");
            }
        }
        else if (selectedPeriod == "month")
        {
            var anchorMonth = new DateOnly(endDate.Year, endDate.Month, 1);
            startDate = anchorMonth.AddMonths(-11);
            endExclusive = anchorMonth.AddMonths(1);
            for (var month = startDate; month < endExclusive; month = month.AddMonths(1))
            {
                bucketStarts.Add(month);
                labels.Add(month.ToString("MMM yy", CultureInfo.InvariantCulture));
            }
        }
        else
        {
            startDate = new DateOnly(endDate.Year, 1, 1);
            endExclusive = startDate.AddYears(1);
            for (var month = startDate; month < endExclusive; month = month.AddMonths(1))
            {
                bucketStarts.Add(month);
                labels.Add(month.ToString("MMM", CultureInfo.InvariantCulture));
            }
        }

        var zones = await dbContext.Zones.AsNoTracking().Where(zone => zone.IsActive)
            .OrderBy(zone => zone.Name).Select(zone => new { zone.Id, zone.Name }).ToListAsync(ct);
        var startUtc = new DateTimeOffset(startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var endUtc = new DateTimeOffset(endExclusive.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var rows = await dbContext.MeterReadings.AsNoTracking()
            .Where(reading => reading.Meter.Zone.IsActive && reading.ReadAtUtc >= startUtc && reading.ReadAtUtc < endUtc)
            .GroupBy(reading => new { reading.Meter.ZoneId, reading.ReadAtUtc.Year, reading.ReadAtUtc.Month, reading.ReadAtUtc.Day })
            .Select(group => new { group.Key.ZoneId, group.Key.Year, group.Key.Month, group.Key.Day, Kwh = group.Sum(reading => reading.ConsumptionKwh) })
            .ToListAsync(ct);
        var series = zones.Select(zone => new ZoneComparisonSeries(zone.Name, bucketStarts.Select((bucket, index) => rows
            .Where(row => row.ZoneId == zone.Id && (selectedPeriod is "day" or "week"
                ? new DateOnly(row.Year, row.Month, row.Day) >= bucket
                    && new DateOnly(row.Year, row.Month, row.Day) < (index + 1 < bucketStarts.Count
                        ? bucketStarts[index + 1]
                        : endExclusive)
                : row.Year == bucket.Year && row.Month == bucket.Month))
            .Sum(row => row.Kwh)).ToArray())).ToArray();
        return Ok(new ZoneComparisonResponse(labels, series));
    }

    [HttpGet("user-status")]
    [Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
    public async Task<ActionResult<UserStatusResponse>> GetUserStatus([FromQuery] int? year, CancellationToken ct)
    {
        var selectedYear = year ?? DateTime.UtcNow.Year;
        if (selectedYear is < 2000 || selectedYear > DateTime.UtcNow.Year)
            return BadRequest(new { message = "Choose a year from 2000 through the current year." });
        var endExclusive = new DateTimeOffset(new DateTime(selectedYear + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var users = dbContext.Users.AsNoTracking().Where(user => user.CreatedAtUtc < endExclusive);
        var response = new UserStatusResponse(selectedYear,
            await users.CountAsync(user => user.IsActive, ct),
            await users.CountAsync(user => !user.IsActive, ct));
        return Ok(response);
    }

    private static decimal SumBucket(
        DateOnly start,
        int days,
        IReadOnlyDictionary<DateOnly, decimal> usageByDate)
    {
        var total = 0m;
        for (var offset = 0; offset < days; offset++)
        {
            total += usageByDate.GetValueOrDefault(start.AddDays(offset));
        }

        return total;
    }

    private sealed record ExportRow(DateOnly Date, string ZoneName, string MeterSerial, decimal ConsumptionKwh);
    private sealed record ExportResult(string? Error, IReadOnlyList<ExportRow>? Rows, string Context);

    private IQueryable<Meter> ApplyZoneScope(IQueryable<Meter> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return query;
        }

        if (User.IsInRole(nameof(UserRole.EndUser))
            && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return query.Where(meter => meter.OwnerId == userId);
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

/// <summary>Summed meter consumption for a calendar month.</summary>
public sealed record UsageMonthResponse(DateOnly Month, decimal ConsumptionKwh);

internal sealed record UsageMonthTotal(int Year, int Month, decimal ConsumptionKwh);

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

/// <summary>Usage totals for matching current and previous report intervals.</summary>
public sealed record UsageTrendPoint(
    string Period,
    DateOnly From,
    DateOnly To,
    decimal CurrentKwh,
    decimal PreviousKwh);

public sealed record ZoneComparisonResponse(IReadOnlyList<string> Labels, IReadOnlyList<ZoneComparisonSeries> Series);

public sealed record ZoneComparisonSeries(string Zone, IReadOnlyList<decimal> Values);

/// <summary>Users created on or before December 31 of the selected year, split by their current active state.</summary>
public sealed record UserStatusResponse(int Year, int Active, int Deactivated);
