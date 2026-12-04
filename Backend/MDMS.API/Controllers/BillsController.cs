using System.Security.Claims;
using MDMS.Application.Common;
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
    public async Task<ActionResult<PagedResult<BillResponse>>> GetBills(
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 5,
        CancellationToken cancellationToken = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        if (!string.IsNullOrWhiteSpace(status) && status is not ("Paid" or "Due" or "Overdue"))
            return BadRequest(new { message = "Choose Paid, Due, or Overdue for bill status." });
        var query = ApplyUserScope(dbContext.Bills.AsNoTracking());
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(bill => bill.Status == status);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        var selectedPage = Math.Min(page, totalPages);
        var bills = await query
            .OrderByDescending(bill => bill.PeriodEnd)
            .ThenBy(bill => bill.Id)
            .Skip((selectedPage - 1) * pageSize)
            .Take(pageSize)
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

        return Ok(new PagedResult<BillResponse>(bills, selectedPage, pageSize, totalCount));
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
