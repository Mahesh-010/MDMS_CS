using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize(Roles = nameof(UserRole.EndUser))]
public sealed class DashboardController(MdmsDbContext db) : ControllerBase
{
    [HttpGet("end-user")]
    public async Task<ActionResult<EndUserDashboardResponse>> GetEndUserDashboard(CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Unauthorized();
        var user = await db.Users.AsNoTracking()
            .Where(item => item.Id == userId && item.Role == UserRole.EndUser)
            .Select(item => new { item.FullName, ZoneName = item.Zone == null ? "" : item.Zone.Name })
            .SingleOrDefaultAsync(ct);
        if (user is null) return NotFound();

        var meters = db.Meters.AsNoTracking().Where(meter => meter.OwnerId == userId);
        var meterIds = meters.Select(meter => meter.Id);
        var latestReading = await db.MeterReadings.AsNoTracking()
            .Where(reading => meterIds.Contains(reading.MeterId))
            .OrderByDescending(reading => reading.ReadAtUtc)
            .Select(reading => (DateTimeOffset?)reading.ReadAtUtc)
            .FirstOrDefaultAsync(ct);
        var currentMonthStart = new DateOnly(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);
        var currentMonthStartUtc = new DateTimeOffset(currentMonthStart.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var nextMonthStartUtc = new DateTimeOffset(currentMonthStart.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var currentMonthKwh = await db.MeterReadings.AsNoTracking()
            .Where(reading => meterIds.Contains(reading.MeterId)
                && reading.ReadAtUtc >= currentMonthStartUtc
                && reading.ReadAtUtc < nextMonthStartUtc)
            .Select(reading => (decimal?)reading.ConsumptionKwh)
            .SumAsync(ct) ?? 0m;
        var latestBill = await db.Bills.AsNoTracking()
            .Where(bill => meterIds.Contains(bill.MeterId))
            .OrderByDescending(bill => bill.PeriodEnd)
            .ThenByDescending(bill => bill.Id)
            .Select(bill => new { bill.Id, bill.AmountInr, bill.DueDate, bill.PeriodEnd })
            .FirstOrDefaultAsync(ct);
        var outstanding = await db.Bills.AsNoTracking()
            .Where(bill => meterIds.Contains(bill.MeterId) && bill.Status != "Paid")
            .Select(bill => (decimal?)bill.AmountInr)
            .SumAsync(ct) ?? 0m;
        var latestPayment = await db.Bills.AsNoTracking()
            .Where(bill => meterIds.Contains(bill.MeterId) && bill.Status == "Paid" && bill.PaidOn != null)
            .OrderByDescending(bill => bill.PaidOn)
            .ThenByDescending(bill => bill.PeriodEnd)
            .Select(bill => new { bill.AmountInr, bill.PaidOn })
            .FirstOrDefaultAsync(ct);
        var primaryMeter = await meters
            .OrderByDescending(meter => meter.Readings.Max(reading => (DateTimeOffset?)reading.ReadAtUtc))
            .ThenBy(meter => meter.SerialNumber)
            .Select(meter => meter.SerialNumber)
            .FirstOrDefaultAsync(ct);

        return Ok(new EndUserDashboardResponse(
            user.FullName,
            user.ZoneName,
            primaryMeter,
            latestReading,
            currentMonthKwh,
            latestBill?.Id,
            latestBill?.AmountInr,
            latestBill?.DueDate,
            outstanding,
            latestPayment?.AmountInr,
            latestPayment?.PaidOn));
    }
}

public sealed record EndUserDashboardResponse(
    string CustomerName,
    string ZoneName,
    string? MeterSerialNumber,
    DateTimeOffset? LastSyncedAtUtc,
    decimal CurrentMonthKwh,
    Guid? LatestBillId,
    decimal? LatestBillAmountInr,
    DateOnly? LatestBillDueDate,
    decimal OutstandingBalanceInr,
    decimal? LastPaymentAmountInr,
    DateOnly? LastPaymentPaidOn);
