using System.Web;
using MDMS.API.Services;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MDMS.Tests;

public sealed class PasswordResetServiceTests
{
    [Fact]
    public async Task ResetTokenIsHashedExpiresAndCanOnlyBeUsedOnce()
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var emailSender = new FakeEmailSender();
        await using var dbContext = new MdmsDbContext(options);
        var user = new AppUser { FullName = "Customer", Email = "customer@example.in" };
        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext, emailSender);
        await service.RequestAsync(" CUSTOMER@EXAMPLE.IN ", CancellationToken.None);

        var resetToken = Assert.Single(await dbContext.PasswordResetTokens.ToListAsync());
        var rawToken = HttpUtility.ParseQueryString(new Uri(emailSender.ResetUrl!).Query)["token"]!;
        Assert.NotEmpty(rawToken);
        Assert.NotEqual(rawToken, resetToken.TokenHash);
        Assert.Equal(DateTimeOffset.UtcNow.AddMinutes(30).Date, resetToken.ExpiresAtUtc.Date);
        Assert.Equal("customer@example.in", emailSender.Recipient);

        Assert.True((await service.ResetAsync(
            "customer@example.in",
            rawToken,
            "New-pass-12345",
            CancellationToken.None)).Succeeded);
        Assert.Equal("hashed:New-pass-12345", user.PasswordHash);
        Assert.NotNull(resetToken.UsedAtUtc);
        Assert.False((await service.ResetAsync(
            "customer@example.in",
            rawToken,
            "Another-pass-12345",
            CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task ResetRequestForUnknownAccountDoesNotSendEmailOrCreateToken()
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var emailSender = new FakeEmailSender();
        await using var dbContext = new MdmsDbContext(options);
        var service = CreateService(dbContext, emailSender);

        await service.RequestAsync("missing@example.in", CancellationToken.None);

        Assert.Null(emailSender.ResetUrl);
        Assert.Empty(await dbContext.PasswordResetTokens.ToListAsync());
    }

    [Fact]
    public async Task ExpiredResetTokenCannotChangePassword()
    {
        var options = new DbContextOptionsBuilder<MdmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var emailSender = new FakeEmailSender();
        await using var dbContext = new MdmsDbContext(options);
        dbContext.Users.Add(new AppUser { FullName = "Customer", Email = "customer@example.in" });
        await dbContext.SaveChangesAsync();

        var service = CreateService(dbContext, emailSender);
        await service.RequestAsync("customer@example.in", CancellationToken.None);
        var token = Assert.Single(await dbContext.PasswordResetTokens.ToListAsync());
        token.ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
        await dbContext.SaveChangesAsync();
        var rawToken = HttpUtility.ParseQueryString(new Uri(emailSender.ResetUrl!).Query)["token"]!;

        Assert.False((await service.ResetAsync(
            "customer@example.in",
            rawToken,
            "New-pass-12345",
            CancellationToken.None)).Succeeded);
        Assert.Equal("", (await dbContext.Users.SingleAsync()).PasswordHash);
    }

    private static PasswordResetService CreateService(MdmsDbContext dbContext, FakeEmailSender emailSender) =>
        new(
            dbContext,
            new FakePasswordHashService(),
            emailSender,
            Options.Create(new PasswordResetOptions
            {
                ResetPageUrl = "http://localhost:5139/Auth/ResetPassword"
            }));

    private sealed class FakeEmailSender : IEmailSender
    {
        public string? Recipient { get; private set; }
        public string? ResetUrl { get; private set; }

        public ValueTask EnqueuePasswordResetAsync(string email, string resetUrl, CancellationToken cancellationToken)
        {
            Recipient = email;
            ResetUrl = resetUrl;
            return ValueTask.CompletedTask;
        }

        public ValueTask EnqueueAccountSetupAsync(
            string email,
            string fullName,
            string setupUrl,
            CancellationToken cancellationToken)
        {
            Recipient = email;
            ResetUrl = setupUrl;
            return ValueTask.CompletedTask;
        }

    }

    private sealed class FakePasswordHashService : IPasswordHashService
    {
        public string HashPassword(AppUser user, string password) => $"hashed:{password}";

        public bool VerifyPassword(AppUser user, string passwordHash, string password) =>
            passwordHash == $"hashed:{password}";
    }
}
