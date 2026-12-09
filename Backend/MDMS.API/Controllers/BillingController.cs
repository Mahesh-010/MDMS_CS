using MDMS.Application.Billing;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/billing")]
[Authorize(Roles = nameof(UserRole.ZoneAdmin) + "," + nameof(UserRole.EnterpriseAdmin))]
public sealed class BillingController(
    MdmsDbContext dbContext,
    IBillingCalculator billingCalculator,
    IOptions<BillingOptions> billingOptions) : ControllerBase
{
    [HttpPost("generate")]
    public async Task<ActionResult<BillGenerationResponse>> Generate(
        GenerateBillRequest request,
        CancellationToken cancellationToken)
    {
        if (request.PeriodStart > request.PeriodEnd)
            return BadRequest(new { message = "Period start must be on or before period end." });

        var meter = await ApplyMeterScope(dbContext.Meters.AsNoTracking())
            .SingleOrDefaultAsync(item => item.Id == request.MeterId, cancellationToken);
        if (meter is null) return NotFound();

        var existing = await dbContext.Bills.AsNoTracking()
            .AnyAsync(bill => bill.MeterId == request.MeterId
                && bill.PeriodStart == request.PeriodStart
                && bill.PeriodEnd == request.PeriodEnd, cancellationToken);
        if (existing)
            return Conflict(new { message = "A bill already exists for this meter and billing period." });

        var fromUtc = new DateTimeOffset(request.PeriodStart.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var untilUtc = new DateTimeOffset(request.PeriodEnd.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var readings = await dbContext.MeterReadings.AsNoTracking()
            .Where(reading => reading.MeterId == request.MeterId
                && reading.ReadAtUtc >= fromUtc
                && reading.ReadAtUtc < untilUtc)
            .OrderBy(reading => reading.ReadAtUtc)
            .ToListAsync(cancellationToken);
        if (readings.Count < 2)
            return BadRequest(new { message = "At least two meter readings are required for the selected period." });

        BillingCalculation calculation;
        try
        {
            calculation = billingCalculator.Calculate(
                readings[0].ReadingValue,
                readings[^1].ReadingValue,
                billingOptions.Value.RatePerKwhInr);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new { message = exception.Message });
        }

        var bill = new Bill
        {
            MeterId = meter.Id,
            PeriodStart = request.PeriodStart,
            PeriodEnd = request.PeriodEnd,
            DueDate = request.DueDate ?? request.PeriodEnd.AddDays(15),
            AmountInr = calculation.AmountInr,
            Status = "Pending",
            Days = readings
                .GroupBy(reading => DateOnly.FromDateTime(reading.ReadAtUtc.UtcDateTime))
                .Select(group => group.Last())
                .Select(reading => new BillDay
            {
                ReadingDate = DateOnly.FromDateTime(reading.ReadAtUtc.UtcDateTime),
                ReadingValue = reading.ReadingValue,
                ConsumptionKwh = reading.ConsumptionKwh,
                CostInr = reading.ConsumptionKwh * calculation.RatePerKwhInr
            }).ToList()
        };

        dbContext.Bills.Add(bill);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return Conflict(new { message = "A bill already exists for this meter and billing period." });
        }

        return Created($"/api/bills/{bill.Id:D}", new BillGenerationResponse(
            bill.Id, bill.MeterId, bill.PeriodStart, bill.PeriodEnd,
            calculation.OpeningReading, calculation.ClosingReading,
            calculation.ConsumptionKwh, calculation.RatePerKwhInr,
            calculation.AmountInr, bill.Status));
    }

    private IQueryable<Meter> ApplyMeterScope(IQueryable<Meter> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin))) return query;
        if (User.IsInRole(nameof(UserRole.ZoneAdmin))
            && Guid.TryParse(User.FindFirst("zone_id")?.Value, out var zoneId))
        {
            return query.Where(meter => meter.ZoneId == zoneId
                && dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive));
        }

        return query.Where(_ => false);
    }
}

/// <summary>Request to generate one bill from persisted meter readings.</summary>
public sealed record GenerateBillRequest
{
    public Guid MeterId { get; init; }
    public DateOnly PeriodStart { get; init; }
    public DateOnly PeriodEnd { get; init; }
    public DateOnly? DueDate { get; init; }
}

/// <summary>Result of fixed-tariff bill generation.</summary>
public sealed record BillGenerationResponse(
    Guid Id,
    Guid MeterId,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    decimal OpeningReading,
    decimal ClosingReading,
    decimal ConsumptionKwh,
    decimal RatePerKwhInr,
    decimal AmountInr,
    string Status);
