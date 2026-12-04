using System.Security.Cryptography;
using System.Text;
using System.Web;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MDMS.API.Services;

public interface IPasswordResetService
{
    Task RequestAsync(string email, CancellationToken cancellationToken);
    Task<bool> ResetAsync(string email, string token, string newPassword, CancellationToken cancellationToken);
}

public sealed class PasswordResetService(
    MdmsDbContext dbContext,
    IPasswordHashService passwordHashService,
    IEmailSender emailSender,
    IOptions<PasswordResetOptions> options) : IPasswordResetService
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(30);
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
            ExpiresAtUtc = now.Add(TokenLifetime)
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        var resetUri = new UriBuilder(resetPageUri);
        var query = HttpUtility.ParseQueryString(resetUri.Query);
        query["email"] = user.Email;
        query["token"] = rawToken;
        resetUri.Query = query.ToString();
        await emailSender.EnqueuePasswordResetAsync(user.Email, resetUri.Uri.ToString(), cancellationToken);
    }

    public async Task<bool> ResetAsync(
        string email,
        string token,
        string newPassword,
        CancellationToken cancellationToken)
    {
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
            return false;
        }

        reset.UsedAtUtc = now;
        reset.User.PasswordHash = passwordHashService.HashPassword(reset.User, newPassword);
        var otherTokens = await dbContext.PasswordResetTokens
            .Where(item => item.UserId == reset.UserId && item.Id != reset.Id && item.UsedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var otherToken in otherTokens)
        {
            otherToken.UsedAtUtc = now;
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }

        return true;
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";
    public string ResetPageUrl { get; set; } = "";
}
