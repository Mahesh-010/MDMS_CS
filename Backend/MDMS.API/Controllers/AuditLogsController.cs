using System.Globalization;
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
[Route("api/audit-logs")]
[Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
public sealed class AuditLogsController(MdmsDbContext dbContext) : ControllerBase
{
    private const int ExportRowLimit = 10_000;

    [HttpGet]
    public async Task<ActionResult<PagedResult<AuditLogResponse>>> GetAuditLogs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? user = null,
        [FromQuery] string? action = null,
        [FromQuery] string? resource = null,
        [FromQuery] string? status = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string sortBy = "occurredAt",
        [FromQuery] string sortDirection = "desc",
        CancellationToken cancellationToken = default)
    {
        if (!PagedQuery.Valid(page, pageSize))
            return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        if (!ValidDateRange(from, to))
            return BadRequest(new { message = "The from date must be on or before the to date." });
        if (!TrySort(sortBy, sortDirection, out var sort, out var descending))
            return BadRequest(new { message = "Choose occurredAt, user, action, resource, status, or entityId and asc or desc direction." });

        var query = ApplyFilters(dbContext.AuditLogs.AsNoTracking(), search, user, action, resource, status, from, to);
        var totalCount = await query.CountAsync(cancellationToken);
        var selectedPage = PagedQuery.SelectedPage(page, pageSize, totalCount);
        var entries = await Sort(query, sort, descending).ThenBy(entry => entry.Id)
            .Skip((selectedPage - 1) * pageSize).Take(pageSize)
            .Select(ToResponseExpression())
            .ToListAsync(cancellationToken);
        return Ok(new PagedResult<AuditLogResponse>(entries, selectedPage, pageSize, totalCount));
    }

    [HttpGet("export.csv")]
    [HttpGet("/api/reports/audit-logs/export.csv")]
    public async Task<IActionResult> ExportCsv(
        [FromQuery] string? search = null,
        [FromQuery] string? user = null,
        [FromQuery] string? action = null,
        [FromQuery] string? resource = null,
        [FromQuery] string? status = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string sortBy = "occurredAt",
        [FromQuery] string sortDirection = "desc",
        CancellationToken cancellationToken = default)
    {
        if (!ValidDateRange(from, to)) return BadRequest(new { message = "The from date must be on or before the to date." });
        if (!TrySort(sortBy, sortDirection, out var sort, out var descending))
            return BadRequest(new { message = "Choose a valid audit sort field and direction." });

        var rows = await Sort(ApplyFilters(dbContext.AuditLogs.AsNoTracking(), search, user, action, resource, status, from, to), sort, descending)
            .ThenBy(entry => entry.Id).Take(ExportRowLimit)
            .Select(ToResponseExpression()).ToListAsync(cancellationToken);
        var csv = new StringBuilder("# Maximum rows: 10000; this export is capped at 10000 matching records.\r\n");
        csv.Append(CsvWriter.Row("OccurredAtUtc", "User", "Action", "Resource", "ResourceId", "Status")).Append("\r\n");
        foreach (var row in rows)
            csv.Append(CsvWriter.Row(row.OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture), row.UserName,
                row.Action, row.Resource, row.EntityId, row.Status)).Append("\r\n");
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", "audit-logs.csv");
    }

    [HttpGet("export.pdf")]
    [HttpGet("/api/reports/audit-logs/export.pdf")]
    public async Task<IActionResult> ExportPdf(
        [FromQuery] string? search = null,
        [FromQuery] string? user = null,
        [FromQuery] string? action = null,
        [FromQuery] string? resource = null,
        [FromQuery] string? status = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] string sortBy = "occurredAt",
        [FromQuery] string sortDirection = "desc",
        CancellationToken cancellationToken = default)
    {
        if (!ValidDateRange(from, to)) return BadRequest(new { message = "The from date must be on or before the to date." });
        if (!TrySort(sortBy, sortDirection, out var sort, out var descending))
            return BadRequest(new { message = "Choose a valid audit sort field and direction." });

        var rows = await Sort(ApplyFilters(dbContext.AuditLogs.AsNoTracking(), search, user, action, resource, status, from, to), sort, descending)
            .ThenBy(entry => entry.Id).Take(ExportRowLimit)
            .Select(ToResponseExpression()).ToListAsync(cancellationToken);
        var generatedAt = DateTimeOffset.UtcNow;
        var pdf = Document.Create(document => document.Page(page =>
        {
            page.Margin(32);
            page.Header().Column(header =>
            {
                header.Item().Text("MDMS Audit Log Report").FontSize(20).Bold();
                header.Item().Text($"Generated {generatedAt:dd MMM yyyy HH:mm} UTC · Maximum rows: 10,000");
                if (from is not null || to is not null) header.Item().Text($"Date range: {from?.ToString("dd MMM yyyy") ?? "Any"} to {to?.ToString("dd MMM yyyy") ?? "Any"}");
            });
            page.Content().PaddingTop(16).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.RelativeColumn(2); columns.RelativeColumn(2); columns.RelativeColumn(2);
                    columns.RelativeColumn(2); columns.RelativeColumn(2); columns.RelativeColumn(1);
                });
                table.Header(header =>
                {
                    header.Cell().Text("Time (UTC)").Bold(); header.Cell().Text("User").Bold();
                    header.Cell().Text("Action").Bold(); header.Cell().Text("Resource").Bold();
                    header.Cell().Text("Resource ID").Bold(); header.Cell().Text("Status").Bold();
                });
                foreach (var row in rows)
                {
                    table.Cell().Text(row.OccurredAtUtc.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture));
                    table.Cell().Text(row.UserName ?? "System"); table.Cell().Text(row.Action);
                    table.Cell().Text(row.Resource); table.Cell().Text(row.EntityId); table.Cell().Text(row.Status);
                }
            });
        })).GeneratePdf();
        return File(pdf, "application/pdf", "audit-logs.pdf");
    }

    private static bool ValidDateRange(DateOnly? from, DateOnly? to) => from is null || to is null || from <= to;

    private static bool TrySort(string sortBy, string sortDirection, out string sort, out bool descending)
    {
        sort = sortBy.Trim().ToLowerInvariant();
        var direction = sortDirection.Trim().ToLowerInvariant();
        descending = direction == "desc";
        return (direction is "asc" or "desc") && (sort is "occurredat" or "user" or "action" or "resource" or "status" or "entityid");
    }

    private static IQueryable<AuditLog> ApplyFilters(IQueryable<AuditLog> query, string? search, string? user,
        string? action, string? resource, string? status, DateOnly? from, DateOnly? to)
    {
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PagedQuery.ContainsPattern(search.Trim());
            query = query.Where(entry => EF.Functions.ILike(entry.Action, pattern, "\\")
                || EF.Functions.ILike(entry.EntityType, pattern, "\\") || EF.Functions.ILike(entry.EntityId, pattern, "\\")
                || EF.Functions.ILike(entry.Outcome, pattern, "\\")
                || entry.User != null && (EF.Functions.ILike(entry.User.FullName, pattern, "\\") || EF.Functions.ILike(entry.User.Email, pattern, "\\")));
        }
        if (!string.IsNullOrWhiteSpace(user))
        {
            var pattern = PagedQuery.ContainsPattern(user.Trim());
            query = query.Where(entry => entry.User != null
                && (EF.Functions.ILike(entry.User.FullName, pattern, "\\") || EF.Functions.ILike(entry.User.Email, pattern, "\\")));
        }
        if (!string.IsNullOrWhiteSpace(action))
        {
            var pattern = PagedQuery.ContainsPattern(action.Trim());
            query = query.Where(entry => EF.Functions.ILike(entry.Action, pattern, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(resource))
        {
            var pattern = PagedQuery.ContainsPattern(resource.Trim());
            query = query.Where(entry => EF.Functions.ILike(entry.EntityType, pattern, "\\"));
        }
        if (!string.IsNullOrWhiteSpace(status))
        {
            var pattern = PagedQuery.ContainsPattern(status.Trim());
            query = query.Where(entry => EF.Functions.ILike(entry.Outcome, pattern, "\\"));
        }
        if (from is DateOnly start)
        {
            var startAt = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(entry => entry.OccurredAtUtc >= startAt);
        }
        if (to is DateOnly end)
        {
            var endExclusive = new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(entry => entry.OccurredAtUtc < endExclusive);
        }
        return query;
    }

    private static IOrderedQueryable<AuditLog> Sort(IQueryable<AuditLog> query, string sort, bool descending) => (sort, descending) switch
    {
        ("occurredat", false) => query.OrderBy(entry => entry.OccurredAtUtc),
        ("occurredat", true) => query.OrderByDescending(entry => entry.OccurredAtUtc),
        ("user", false) => query.OrderBy(entry => entry.User == null ? "" : entry.User.FullName),
        ("user", true) => query.OrderByDescending(entry => entry.User == null ? "" : entry.User.FullName),
        ("action", false) => query.OrderBy(entry => entry.Action),
        ("action", true) => query.OrderByDescending(entry => entry.Action),
        ("resource", false) => query.OrderBy(entry => entry.EntityType),
        ("resource", true) => query.OrderByDescending(entry => entry.EntityType),
        ("status", false) => query.OrderBy(entry => entry.Outcome),
        ("status", true) => query.OrderByDescending(entry => entry.Outcome),
        ("entityid", false) => query.OrderBy(entry => entry.EntityId),
        ("entityid", true) => query.OrderByDescending(entry => entry.EntityId),
        _ => query.OrderByDescending(entry => entry.OccurredAtUtc)
    };

    private static System.Linq.Expressions.Expression<Func<AuditLog, AuditLogResponse>> ToResponseExpression() => entry =>
        new AuditLogResponse(entry.Id, entry.UserId, entry.User == null ? null : entry.User.FullName,
            entry.Action, entry.EntityType, entry.EntityId, entry.Outcome, entry.OccurredAtUtc);
}

/// <summary>Describes a recorded administrative action without exposing audit metadata.</summary>
public sealed record AuditLogResponse(
    Guid Id,
    Guid? UserId,
    string? UserName,
    string Action,
    string Resource,
    string EntityId,
    string Status,
    DateTimeOffset OccurredAtUtc);
