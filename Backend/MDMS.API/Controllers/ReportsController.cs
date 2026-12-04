using System.Globalization;
using System.Security.Claims;
using System.Text;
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
            csv.Append(Csv(row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))).Append(',')
                .Append(Csv(row.ZoneName)).Append(',').Append(Csv(row.MeterSerial)).Append(',')
                .Append(row.ConsumptionKwh.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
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
        if (from == default || to == default || from > to || to > today || to.DayNumber - from.DayNumber > 365)
            return new ExportResult("Choose a valid date range no later than today and no longer than 366 days.", null, "");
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

    private static string Csv(string value)
    {
        var safe = value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;
        return "\"" + safe.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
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

    [HttpGet("trend")]
    [ProducesResponseType<IReadOnlyList<UsageTrendPoint>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<UsageTrendPoint>>> GetUsageTrend(
        [FromQuery] int days = 30,
        [FromQuery] Guid? meterId = null,
        CancellationToken cancellationToken = default)
    {
        if (days is not (7 or 30 or 90))
        {
            return BadRequest(new { message = "Choose a usage period of 7, 30, or 90 days." });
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
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var currentStart = today.AddDays(1 - days);
        var previousStart = currentStart.AddDays(-days);
        var endExclusive = today.AddDays(1);
        var fromUtc = new DateTimeOffset(previousStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var toUtc = new DateTimeOffset(endExclusive.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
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
        var bucketSize = days == 7 ? 1 : 7;
        var trend = new List<UsageTrendPoint>();
        for (var offset = 0; offset < days; offset += bucketSize)
        {
            var bucketDays = Math.Min(bucketSize, days - offset);
            var currentBucketStart = currentStart.AddDays(offset);
            var previousBucketStart = previousStart.AddDays(offset);
            var label = days == 7
                ? currentBucketStart.ToString("dd MMM", CultureInfo.InvariantCulture)
                : $"Week {trend.Count + 1}";

            trend.Add(new UsageTrendPoint(
                label,
                currentBucketStart,
                currentBucketStart.AddDays(bucketDays - 1),
                SumBucket(currentBucketStart, bucketDays, usageByDate),
                SumBucket(previousBucketStart, bucketDays, usageByDate)));
        }

        return Ok(trend);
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
