using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/audit-logs")]
[Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
public sealed class AuditLogsController(MdmsDbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AuditLogResponse>>> GetAuditLogs(
        [FromQuery] int take = 50,
        CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 100)
        {
            return BadRequest(new { message = "Choose between 1 and 100 audit records." });
        }

        var entries = await dbContext.AuditLogs
            .AsNoTracking()
            .OrderByDescending(entry => entry.OccurredAtUtc)
            .Take(take)
            .Select(entry => new AuditLogResponse(
                entry.Id,
                entry.UserId,
                entry.User == null ? null : entry.User.FullName,
                entry.Action,
                entry.EntityType,
                entry.EntityId,
                entry.OccurredAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(entries);
    }
}

/// <summary>Describes a recorded administrative action.</summary>
public sealed record AuditLogResponse(
    Guid Id,
    Guid? UserId,
    string? UserName,
    string Action,
    string EntityType,
    string EntityId,
    DateTimeOffset OccurredAtUtc);
