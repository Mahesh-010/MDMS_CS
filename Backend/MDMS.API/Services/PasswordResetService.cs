using System.Security.Cryptography;
using System.Text;
using System.Web;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace MDMS.API.Services;

public interface IPasswordResetService
{
    Task RequestAsync(string email, CancellationToken cancellationToken);
    Task SendAccountSetupAsync(Guid userId, CancellationToken cancellationToken);
    Task<PasswordResetOutcome> ResetAsync(string email, string token, string newPassword, CancellationToken cancellationToken);
}

public sealed record PasswordResetOutcome(bool Succeeded, string? ErrorMessage = null);

public sealed class PasswordResetService(
    MdmsDbContext dbContext,
    IPasswordHashService passwordHashService,
    IEmailSender emailSender,
    IOptions<PasswordResetOptions> options,
    UserManager<AppUser>? userManager = null) : IPasswordResetService
{
    private static readonly TimeSpan ResetTokenLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan SetupTokenLifetime = TimeSpan.FromHours(48);
    private readonly PasswordResetOptions _options = options.Value;

    public async Task RequestAsync(string email, CancellationToken cancellationToken)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var resetPageUri = new Uri(_options.ResetPageUrl);
        var user = await dbContext.Users.SingleOrDefaultAsync(
            account => account.Email == normalizedEmail && account.IsActive,
            cancellationToken);
        if (user is null)
        {
            return;
        }

        var rawToken = await IssueTokenAsync(user, ResetTokenLifetime, cancellationToken);
        var resetUrl = BuildActionUrl(resetPageUri, user.Email, rawToken, isSetup: false);
        await emailSender.EnqueuePasswordResetAsync(user.Email, resetUrl, cancellationToken);
    }

    public async Task SendAccountSetupAsync(Guid userId, CancellationToken cancellationToken)
    {
        var resetPageUri = new Uri(_options.ResetPageUrl);
        var user = await dbContext.Users.SingleOrDefaultAsync(
            account => account.Id == userId && account.IsActive,
            cancellationToken);
        if (user is null)
        {
            return;
        }

        var rawToken = await IssueTokenAsync(user, SetupTokenLifetime, cancellationToken);
        var setupUrl = BuildActionUrl(resetPageUri, user.Email, rawToken, isSetup: true);
        await emailSender.EnqueueAccountSetupAsync(user.Email, user.FullName, setupUrl, cancellationToken);
    }

    public async Task<PasswordResetOutcome> ResetAsync(
        string email,
        string token,
        string newPassword,
        CancellationToken cancellationToken)
    {
        var policyErrors = PasswordPolicyValidator.Validate(newPassword);
        if (policyErrors.Count > 0)
        {
            return new PasswordResetOutcome(false, string.Join(" ", policyErrors));
        }

        var normalizedEmail = email.Trim().ToLowerInvariant();
        var tokenHash = HashToken(token);
        var reset = await dbContext.PasswordResetTokens
            .Include(item => item.User)
            .SingleOrDefaultAsync(
                item => item.TokenHash == tokenHash && item.User.Email == normalizedEmail,
                cancellationToken);
        var now = DateTimeOffset.UtcNow;
        if (reset is null
            || reset.User is null
            || !reset.User.IsActive
            || reset.UsedAtUtc is not null
            || reset.ExpiresAtUtc <= now)
        {
            return new PasswordResetOutcome(false, "The password reset link is invalid or has expired. Request a new link.");
        }

        var wasSetup = reset.User.IsSetupPending;
        reset.UsedAtUtc = now;
        reset.User.IsSetupPending = false;
        reset.User.TokenVersion++;
        reset.User.VersionStamp = Guid.NewGuid();
        var otherTokens = await dbContext.PasswordResetTokens
            .Where(item => item.UserId == reset.UserId && item.Id != reset.Id && item.UsedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var otherToken in otherTokens)
        {
            otherToken.UsedAtUtc = now;
        }

        dbContext.AuditLogs.Add(new AuditLog
        {
            UserId = reset.User.Id,
            ZoneId = reset.User.ZoneId,
            Action = wasSetup ? "CompleteAccountSetup" : "ResetPassword",
            EntityType = nameof(AppUser),
            EntityId = reset.User.Id.ToString(),
            Outcome = "Success",
            Details = wasSetup ? "Completed account setup via one-time setup link." : "Password updated via reset token."
        });

        try
        {
            if (userManager is null)
            {
                reset.User.PasswordHash = passwordHashService.HashPassword(reset.User, newPassword);
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            else
            {
                var identityToken = await userManager.GeneratePasswordResetTokenAsync(reset.User);
                var identityReset = await userManager.ResetPasswordAsync(reset.User, identityToken, newPassword);
                if (!identityReset.Succeeded)
                    return new PasswordResetOutcome(false, "The new password does not meet the account policy.");
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return new PasswordResetOutcome(false, "The password reset link has already been used.");
        }

        return new PasswordResetOutcome(true);
    }

    private async Task<string> IssueTokenAsync(AppUser user, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var tokenHash = HashToken(rawToken);
        var previousTokens = await dbContext.PasswordResetTokens
            .Where(item => item.UserId == user.Id && item.UsedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var previousToken in previousTokens)
        {
            previousToken.UsedAtUtc = now;
        }

        dbContext.PasswordResetTokens.Add(new PasswordResetToken
        {
            UserId = user.Id,
            TokenHash = tokenHash,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.Add(lifetime)
        });
        await dbContext.SaveChangesAsync(cancellationToken);
        return rawToken;
    }

    private static string BuildActionUrl(Uri resetPageUri, string email, string rawToken, bool isSetup)
    {
        var resetUri = new UriBuilder(resetPageUri);
        var query = HttpUtility.ParseQueryString(resetUri.Query);
        query["email"] = email;
        query["token"] = rawToken;
        if (isSetup)
        {
            query["setup"] = "true";
        }

        resetUri.Query = query.ToString();
        return resetUri.Uri.ToString();
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";
    public string ResetPageUrl { get; set; } = "";
}
