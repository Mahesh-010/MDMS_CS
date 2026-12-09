using System.Security.Claims;
using System.Globalization;
using MDMS.Application.Common;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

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
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] string sortBy = "periodEnd",
        [FromQuery] string sortDirection = "desc",
        CancellationToken cancellationToken = default)
    {
        if (page < 1 || pageSize is < 1 or > 100)
            return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        if (!string.IsNullOrWhiteSpace(status) && status is not ("Paid" or "Pending" or "Overdue"))
            return BadRequest(new { message = "Choose Pending, Paid, or Overdue for bill status." });
        var query = ApplyUserScope(dbContext.Bills.AsNoTracking());
        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(bill => bill.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PagedQuery.ContainsPattern(search.Trim());
            query = query.Where(bill => EF.Functions.ILike(bill.Meter.SerialNumber, pattern, "\\")
                || EF.Functions.ILike(bill.Meter.Owner.FullName, pattern, "\\") || EF.Functions.ILike(bill.Meter.Zone.Name, pattern, "\\"));
        }

        var sort = sortBy.ToLowerInvariant(); var direction = sortDirection.ToLowerInvariant();
        if (sort is not ("periodend" or "customer" or "zone" or "amount" or "status" or "duedate") || direction is not ("asc" or "desc"))
            return BadRequest(new { message = "Choose periodEnd, customer, zone, amount, status, or dueDate and asc or desc direction." });

        var totalCount = await query.CountAsync(cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)pageSize));
        var selectedPage = Math.Min(page, totalPages);
        var sorted = (sort, direction == "desc") switch
        {
            ("customer", false) => query.OrderBy(bill => bill.Meter.Owner.FullName),
            ("customer", true) => query.OrderByDescending(bill => bill.Meter.Owner.FullName),
            ("zone", false) => query.OrderBy(bill => bill.Meter.Zone.Name),
            ("zone", true) => query.OrderByDescending(bill => bill.Meter.Zone.Name),
            ("amount", false) => query.OrderBy(bill => bill.AmountInr),
            ("amount", true) => query.OrderByDescending(bill => bill.AmountInr),
            ("status", false) => query.OrderBy(bill => bill.Status),
            ("status", true) => query.OrderByDescending(bill => bill.Status),
            ("duedate", false) => query.OrderBy(bill => bill.DueDate),
            ("duedate", true) => query.OrderByDescending(bill => bill.DueDate),
            ("periodend", false) => query.OrderBy(bill => bill.PeriodEnd),
            _ => query.OrderByDescending(bill => bill.PeriodEnd)
        };
        var bills = await sorted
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
                bill.PaidOn,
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
                item.PaidOn,
                item.AmountInr,
                item.Status))
            .SingleOrDefaultAsync(cancellationToken);

        return bill is null ? NotFound() : Ok(bill);
    }

    [HttpGet("{id:guid}/details")]
    public async Task<ActionResult<BillDetailResponse>> GetDetails(Guid id, CancellationToken ct)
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
                item.PaidOn,
                item.AmountInr,
                item.Status))
            .SingleOrDefaultAsync(ct);
        if (bill is null) return NotFound();
        var days = await dbContext.BillDays.AsNoTracking()
            .Where(day => day.BillId == id)
            .OrderBy(day => day.ReadingDate)
            .Select(day => new BillDayResponse(day.ReadingDate, day.ReadingValue, day.ConsumptionKwh, day.CostInr))
            .ToListAsync(ct);
        return Ok(new BillDetailResponse(bill, days.Sum(day => day.ConsumptionKwh), days));
    }

    [HttpPost("{id:guid}/payments/mock")]
    public async Task<ActionResult<PaymentResponse>> PayMock(Guid id, MockPaymentRequest request, CancellationToken cancellationToken)
    {
        if (!User.IsInRole(nameof(UserRole.EndUser))) return Forbid();
        if (request.Method is not ("UPI" or "Card" or "Net Banking"))
            return BadRequest(new { message = "Choose UPI, Card, or Net Banking." });
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var ownerId)) return Unauthorized();

        var bill = await dbContext.Bills.SingleOrDefaultAsync(item => item.Id == id && item.Meter.OwnerId == ownerId, cancellationToken);
        if (bill is null) return NotFound();
        if (bill.Status == "Paid") return Conflict(new { message = "This bill has already been paid." });

        var transaction = new PaymentTransaction
        {
            BillId = bill.Id,
            AmountInr = bill.AmountInr,
            Method = request.Method,
            Status = request.SimulateFailure ? "Failed" : "Succeeded",
            ReferenceNumber = $"MOCK-{Guid.NewGuid():N}"[..18].ToUpperInvariant()
        };
        dbContext.PaymentTransactions.Add(transaction);
        if (!request.SimulateFailure)
        {
            bill.Status = "Paid";
            bill.PaidOn = DateOnly.FromDateTime(DateTime.UtcNow);
        }
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(new PaymentResponse(transaction.Id, transaction.ReferenceNumber, transaction.AmountInr,
            transaction.Method, transaction.Status, transaction.CreatedAtUtc, bill.Status));
    }

    [HttpGet("{id:guid}/payments")]
    public async Task<ActionResult<IReadOnlyList<PaymentResponse>>> GetPayments(Guid id, CancellationToken cancellationToken)
    {
        if (!User.IsInRole(nameof(UserRole.EndUser))) return Forbid();
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var ownerId)) return Unauthorized();
        var allowed = await ApplyUserScope(dbContext.Bills.AsNoTracking())
            .AnyAsync(bill => bill.Id == id && bill.Meter.OwnerId == ownerId, cancellationToken);
        if (!allowed) return NotFound();
        var payments = await dbContext.PaymentTransactions.AsNoTracking()
            .Where(payment => payment.BillId == id)
            .OrderByDescending(payment => payment.CreatedAtUtc)
            .Select(payment => new PaymentResponse(payment.Id, payment.ReferenceNumber, payment.AmountInr,
                payment.Method, payment.Status, payment.CreatedAtUtc, payment.Bill.Status))
            .ToListAsync(cancellationToken);
        return Ok(payments);
    }

    [HttpGet("{id:guid}/pdf")]
    public async Task<IActionResult> DownloadPdf(Guid id, CancellationToken ct)
    {
        var bill = await ApplyUserScope(dbContext.Bills.AsNoTracking())
            .Where(item => item.Id == id)
            .Select(item => new
            {
                item.Id,
                item.PeriodStart,
                item.PeriodEnd,
                item.Meter.SerialNumber,
                ZoneName = item.Meter.Zone.Name
            })
            .SingleOrDefaultAsync(ct);
        if (bill is null) return NotFound();

        var days = await dbContext.BillDays.AsNoTracking()
            .Where(day => day.BillId == id)
            .OrderBy(day => day.ReadingDate)
            .Select(day => new BillDayResponse(day.ReadingDate, day.ReadingValue, day.ConsumptionKwh, day.CostInr))
            .ToListAsync(ct);
        var totalKwh = days.Sum(day => day.ConsumptionKwh);
        var generatedAt = DateTimeOffset.UtcNow;
        var pdf = Document.Create(document => document.Page(page =>
        {
            page.Margin(36);
            page.Header().Column(column =>
            {
                column.Item().Text("MDMS Electricity Bill").FontSize(20).Bold();
                column.Item().Text($"Billing period: {bill.PeriodStart:dd MMM yyyy} – {bill.PeriodEnd:dd MMM yyyy}");
                column.Item().Text($"Generated: {generatedAt:dd MMM yyyy HH:mm} UTC");
                column.Item().Text($"Zone: {bill.ZoneName}    Meter: {bill.SerialNumber}");
            });
            page.Content().PaddingTop(18).Column(content =>
            {
                content.Item().Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.RelativeColumn(2);
                        columns.RelativeColumn(2);
                        columns.RelativeColumn(2);
                        columns.RelativeColumn(2);
                    });
                    table.Header(header =>
                    {
                        header.Cell().Text("Date").Bold();
                        header.Cell().Text("Reading").Bold();
                        header.Cell().Text("Consumption (kWh)").Bold();
                        header.Cell().Text("Stored cost (INR)").Bold();
                    });
                    foreach (var day in days)
                    {
                        table.Cell().Text(day.Date.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));
                        table.Cell().Text(day.Reading.ToString("N3", CultureInfo.InvariantCulture));
                        table.Cell().Text(day.ConsumptionKwh.ToString("N3", CultureInfo.InvariantCulture));
                        table.Cell().Text(day.CostInr.ToString("N2", CultureInfo.InvariantCulture));
                    }
                });
                content.Item().PaddingTop(12).Text($"Stored total consumption: {totalKwh.ToString("N3", CultureInfo.InvariantCulture)} kWh").Bold();
            });
        })).GeneratePdf();

        return File(pdf, "application/pdf", $"bill-{id}.pdf");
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
    DateOnly? PaidOn,
    decimal AmountInr,
    string Status);

public sealed record BillDayResponse(DateOnly Date, decimal Reading, decimal ConsumptionKwh, decimal CostInr);
public sealed record BillDetailResponse(BillResponse Bill, decimal TotalKwh, IReadOnlyList<BillDayResponse> Days);

/// <summary>Request for an internal simulated bill payment.</summary>
public sealed record MockPaymentRequest(string Method, bool SimulateFailure = false);

/// <summary>Represents a simulated payment result.</summary>
public sealed record PaymentResponse(Guid Id, string ReferenceNumber, decimal AmountInr, string Method,
    string Status, DateTimeOffset CreatedAtUtc, string BillStatus);
