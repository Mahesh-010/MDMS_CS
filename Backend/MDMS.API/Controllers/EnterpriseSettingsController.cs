using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/settings/enterprise")]
[Authorize(Roles = nameof(UserRole.EnterpriseAdmin))]
public sealed class EnterpriseSettingsController(MdmsDbContext db) : ControllerBase
{
    private static readonly HashSet<string> AllowedCurrencies = ["INR", "USD", "EUR", "GBP", "AUD", "CAD", "JPY"];
    private static readonly HashSet<string> AllowedLanguages = ["en-IN", "en-US", "en-GB", "hi-IN", "kn-IN"];

    [HttpGet]
    public async Task<ActionResult<EnterpriseSettingsResponse>> Get(CancellationToken ct)
    {
        var settings = await db.EnterpriseSettings.AsNoTracking().OrderBy(item => item.Id).FirstOrDefaultAsync(ct);
        return settings is null ? NotFound(new { message = "Enterprise settings have not been initialized." }) : Ok(ToResponse(settings));
    }

    [HttpPut]
    public async Task<ActionResult<EnterpriseSettingsResponse>> Update(SaveEnterpriseSettingsRequest request, CancellationToken ct)
    {
        if (!AllowedCurrencies.Contains(request.Currency))
            ModelState.AddModelError(nameof(request.Currency), "Choose a supported currency.");
        if (!AllowedLanguages.Contains(request.DefaultLanguage))
            ModelState.AddModelError(nameof(request.DefaultLanguage), "Choose a supported language.");
        if (!IsValidIanaTimeZone(request.TimeZone))
            ModelState.AddModelError(nameof(request.TimeZone), "Enter a valid IANA time zone ID, such as Asia/Kolkata.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var settings = await db.EnterpriseSettings.OrderBy(item => item.Id).FirstOrDefaultAsync(ct);
        if (settings is null) return NotFound(new { message = "Enterprise settings have not been initialized." });
        if (settings.ConcurrencyStamp != request.ConcurrencyStamp)
            return Conflict(new { message = "Enterprise settings changed since you opened this page. Refresh and try again." });

        settings.DataRetentionDays = request.DataRetentionDays;
        settings.AutoLogoutMinutes = request.AutoLogoutMinutes;
        settings.AuditLogRetentionDays = request.AuditLogRetentionDays;
        settings.TimeZone = request.TimeZone.Trim();
        settings.DefaultLanguage = request.DefaultLanguage;
        settings.Currency = request.Currency;
        settings.EmailNotificationsEnabled = request.EmailNotificationsEnabled;
        settings.SmsNotificationsEnabled = request.SmsNotificationsEnabled;
        settings.UpdatedAtUtc = DateTimeOffset.UtcNow;
        settings.ConcurrencyStamp = Guid.NewGuid();
        db.AuditLogs.Add(new AuditLog
        {
            UserId = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null,
            Action = "Update",
            EntityType = nameof(EnterpriseSettings),
            EntityId = settings.Id.ToString(),
            Outcome = "Success",
            Details = "Enterprise settings updated."
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(new { message = "Enterprise settings changed since you opened this page. Refresh and try again." }); }

        return Ok(ToResponse(settings));
    }

    private static bool IsValidIanaTimeZone(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || (value != "UTC" && !value.Contains('/'))) return false;
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(value); return true; }
        catch (TimeZoneNotFoundException) { return false; }
        catch (InvalidTimeZoneException) { return false; }
    }

    private static EnterpriseSettingsResponse ToResponse(EnterpriseSettings item) => new(
        item.Id, item.DataRetentionDays, item.AutoLogoutMinutes, item.AuditLogRetentionDays, item.TimeZone,
        item.DefaultLanguage, item.Currency, item.EmailNotificationsEnabled, item.SmsNotificationsEnabled,
        item.UpdatedAtUtc, item.ConcurrencyStamp);
}

public sealed record SaveEnterpriseSettingsRequest
{
    [Range(30, 3650)] public int DataRetentionDays { get; init; }
    [Range(5, 240)] public int AutoLogoutMinutes { get; init; }
    [Range(30, 3650)] public int AuditLogRetentionDays { get; init; }
    [Required, StringLength(64)] public string TimeZone { get; init; } = "";
    [Required, StringLength(16)] public string DefaultLanguage { get; init; } = "";
    [Required, StringLength(3)] public string Currency { get; init; } = "";
    public bool EmailNotificationsEnabled { get; init; }
    public bool SmsNotificationsEnabled { get; init; }
    [Required] public Guid ConcurrencyStamp { get; init; }
}

public sealed record EnterpriseSettingsResponse(
    Guid Id, int DataRetentionDays, int AutoLogoutMinutes, int AuditLogRetentionDays, string TimeZone,
    string DefaultLanguage, string Currency, bool EmailNotificationsEnabled, bool SmsNotificationsEnabled,
    DateTimeOffset UpdatedAtUtc, Guid ConcurrencyStamp);
