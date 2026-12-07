using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Application.Authentication;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController(MdmsDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<NotificationPage>> Get([FromQuery] bool? unread, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        if (page < 1 || pageSize is < 1 or > 100) return BadRequest(new { message = "Page must be positive and pageSize must be between 1 and 100." });
        if (!CurrentUserId(out var userId)) return Unauthorized();
        var query = db.Notifications.AsNoTracking().Where(item => item.UserId == userId);
        if (unread.HasValue) query = query.Where(item => item.IsRead != unread.Value);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(item => item.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new NotificationItem(item.Id, item.Title, item.Message, item.Type, item.IsRead, item.CreatedAtUtc, item.RelatedEntityType, item.RelatedEntityId)).ToListAsync(ct);
        var unreadCount = await db.Notifications.CountAsync(item => item.UserId == userId && !item.IsRead, ct);
        return Ok(new NotificationPage(items, total, unreadCount, page, pageSize));
    }

    [HttpPatch("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        if (!CurrentUserId(out var userId)) return Unauthorized();
        var item = await db.Notifications.SingleOrDefaultAsync(n => n.Id == id && n.UserId == userId, ct);
        if (item is null) return NotFound();
        item.IsRead = true;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        if (!CurrentUserId(out var userId)) return Unauthorized();
        await db.Notifications.Where(n => n.UserId == userId && !n.IsRead).ExecuteUpdateAsync(setters => setters.SetProperty(n => n.IsRead, true), ct);
        return NoContent();
    }

    private bool CurrentUserId(out Guid id) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out id);
}

public sealed record NotificationItem(Guid Id, string Title, string Message, string Type, bool IsRead, DateTimeOffset CreatedAtUtc, string? RelatedEntityType, string? RelatedEntityId);
public sealed record NotificationPage(IReadOnlyList<NotificationItem> Items, int TotalCount, int UnreadCount, int Page, int PageSize);

[ApiController]
[Route("api/settings")]
[Authorize]
public sealed class AccountSettingsController(MdmsDbContext db, UserManager<AppUser> userManager) : ControllerBase
{
    [HttpGet("profile")]
    public async Task<ActionResult<ProfileSettingsResponse>> GetProfile(CancellationToken ct)
    {
        if (!CurrentUserId(out var id)) return Unauthorized();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == id)
            .Select(u => new { u.FullName, u.Email, u.Phone, u.NotificationPreferences }).SingleOrDefaultAsync(ct);
        if (user is null) return NotFound();
        return Ok(new ProfileSettingsResponse(user.FullName, user.Email, user.Phone,
            user.NotificationPreferences == null || user.NotificationPreferences.EmailEnabled,
            user.NotificationPreferences != null && user.NotificationPreferences.SmsEnabled));
    }

    [HttpPut("profile")]
    public async Task<IActionResult> UpdateProfile(UpdateProfileSettingsRequest request, CancellationToken ct)
    {
        if (!CurrentUserId(out var id)) return Unauthorized();
        var user = await db.Users.Include(u => u.NotificationPreferences).SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return NotFound();
        user.FullName = request.FullName.Trim();
        user.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        var preferences = user.NotificationPreferences ?? new UserNotificationPreferences { UserId = id };
        preferences.EmailEnabled = request.EmailNotifications;
        preferences.SmsEnabled = request.SmsNotifications;
        preferences.UpdatedAtUtc = DateTimeOffset.UtcNow;
        if (user.NotificationPreferences is null) db.UserNotificationPreferences.Add(preferences);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        if (!CurrentUserId(out var id)) return Unauthorized();
        var user = await db.Users.SingleOrDefaultAsync(item => item.Id == id, ct);
        if (user is null) return NotFound();

        var errors = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        void AddError(string field, string message)
        {
            if (!errors.TryGetValue(field, out var fieldErrors))
            {
                fieldErrors = [];
                errors[field] = fieldErrors;
            }
            fieldErrors.Add(message);
        }

        var currentPasswordMatches = await userManager.CheckPasswordAsync(user, request.CurrentPassword);
        if (!currentPasswordMatches) AddError(nameof(request.CurrentPassword), "The current password is incorrect.");

        foreach (var policyError in PasswordPolicyValidator.Validate(request.NewPassword))
            AddError(nameof(request.NewPassword), policyError);
        if (!string.Equals(request.NewPassword, request.ConfirmPassword, StringComparison.Ordinal))
            AddError(nameof(request.ConfirmPassword), "The confirmation password does not match.");
        if (currentPasswordMatches
            && await userManager.CheckPasswordAsync(user, request.NewPassword))
            AddError(nameof(request.NewPassword), "Choose a password different from your current password.");

        if (errors.Count > 0)
        {
            return BadRequest(new
            {
                errors = errors.ToDictionary(pair => char.ToLowerInvariant(pair.Key[0]) + pair.Key[1..], pair => pair.Value.ToArray())
            });
        }

        user.TokenVersion++;
        user.VersionStamp = Guid.NewGuid();
        db.AuditLogs.Add(new AuditLog
        {
            UserId = user.Id,
            ZoneId = user.ZoneId,
            Action = "ChangePassword",
            EntityType = nameof(AppUser),
            EntityId = user.Id.ToString(),
            Outcome = "Success",
            Details = "The user changed their account password."
        });
        var passwordChange = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!passwordChange.Succeeded)
            return BadRequest(new { errors = new { newPassword = passwordChange.Errors.Select(error => error.Description) } });
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private bool CurrentUserId(out Guid id) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out id);
}

public sealed record ProfileSettingsResponse(string FullName, string Email, string? Phone, bool EmailNotifications, bool SmsNotifications);
public sealed record UpdateProfileSettingsRequest
{
    [Required, StringLength(160, MinimumLength = 2)] public string FullName { get; init; } = "";
    [Phone, StringLength(32)] public string? Phone { get; init; }
    public bool EmailNotifications { get; init; }
    public bool SmsNotifications { get; init; }
}

public sealed class ChangePasswordRequest
{
    [Required] public string CurrentPassword { get; init; } = "";
    [Required] public string NewPassword { get; init; } = "";
    [Required] public string ConfirmPassword { get; init; } = "";
}
