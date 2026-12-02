using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/bills")]
[Authorize]
public sealed class BillsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BillResponse>>> GetBills(
        [FromQuery] string? status,
        CancellationToken cancellationToken)
    {
        var query = ApplyUserScope(dbContext.Bills.AsNoTracking());
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(bill => bill.Status == status);
        }

        var bills = await query
            .OrderByDescending(bill => bill.PeriodEnd)
            .Select(bill => new BillResponse(
                bill.Id,
                bill.MeterId,
                bill.Meter.SerialNumber,
                bill.Meter.Owner.FullName,
                bill.Meter.Zone.Name,
                bill.PeriodStart,
                bill.PeriodEnd,
                bill.DueDate,
                bill.AmountInr,
                bill.Status))
            .ToListAsync(cancellationToken);

        return Ok(bills);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<BillResponse>> GetBill(Guid id, CancellationToken cancellationToken)
    {
        var bill = await ApplyUserScope(dbContext.Bills.AsNoTracking())
            .Where(item => item.Id == id)
            .Select(item => new BillResponse(
                item.Id,
                item.MeterId,
                item.Meter.SerialNumber,
                item.Meter.Owner.FullName,
                item.Meter.Zone.Name,
                item.PeriodStart,
                item.PeriodEnd,
                item.DueDate,
                item.AmountInr,
                item.Status))
            .SingleOrDefaultAsync(cancellationToken);

        return bill is null ? NotFound() : Ok(bill);
    }

    private IQueryable<Bill> ApplyUserScope(IQueryable<Bill> query)
    {
        if (User.IsInRole(nameof(UserRole.EnterpriseAdmin)))
        {
            return query;
        }

        if (User.IsInRole(nameof(UserRole.ZoneAdmin))
            && Guid.TryParse(User.FindFirstValue("zone_id"), out var zoneId))
        {
            return query.Where(bill => bill.Meter.ZoneId == zoneId
                && dbContext.Zones.Any(zone => zone.Id == zoneId && zone.IsActive));
        }

        if (User.IsInRole(nameof(UserRole.EndUser))
            && Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return query.Where(bill => bill.Meter.OwnerId == userId);
        }

        return query.Where(_ => false);
    }
}

public sealed record BillResponse(
    Guid Id,
    Guid MeterId,
    string MeterSerialNumber,
    string CustomerName,
    string ZoneName,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    DateOnly DueDate,
    decimal AmountInr,
    string Status);
