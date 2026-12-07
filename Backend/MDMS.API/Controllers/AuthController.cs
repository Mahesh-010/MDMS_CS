using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using MDMS.Application.Abstractions;
using MDMS.Application.Authentication;
using MDMS.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    IAuthService authentication,
    IPasswordResetService passwordResetService,
    IUserRepository userRepository) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType<LoginResult>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<LoginResult>> Login(
        LoginRequest request,
        CancellationToken cancellationToken)
    {
        var result = await authentication.AuthenticateAsync(
            new LoginCommand(request.Email, request.Password, request.Role),
            cancellationToken);
        if (result is null)
        {
            return Unauthorized(new ProblemDetails
            {
                Title = "Authentication failed",
                Detail = "Email, password, or role is incorrect, or account setup is still pending.",
                Status = StatusCodes.Status401Unauthorized
            });
        }

        return Ok(result);
    }

    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await authentication.LogoutAsync(userId, cancellationToken);
        }

        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [EnableRateLimiting("password-reset")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> RequestPasswordReset(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        await passwordResetService.RequestAsync(request.Email, cancellationToken);
        return Accepted(new { message = "If an active account matches that email, password reset instructions will be sent." });
    }

    [AllowAnonymous]
    [HttpPost("reset-password")]
    [EnableRateLimiting("password-reset")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword(
        ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var outcome = await passwordResetService.ResetAsync(
            request.Email,
            request.Token,
            request.NewPassword,
            cancellationToken);
        return outcome.Succeeded
            ? NoContent()
            : BadRequest(new ProblemDetails
            {
                Title = "Password reset failed",
                Detail = outcome.ErrorMessage ?? "The password reset link is invalid or has expired.",
                Status = StatusCodes.Status400BadRequest
            });
    }

    [Authorize]
    [HttpGet("me")]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<CurrentUserResponse>> GetCurrentUser(CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Unauthorized();
        }

        var user = await userRepository.FindByIdAsync(userId, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        return Ok(new CurrentUserResponse(
            user.Id.ToString(),
            user.FullName,
            user.Email,
            user.Role.ToString(),
            user.ZoneId,
            user.Zone?.Name));
    }
}

public sealed record ForgotPasswordRequest
{
    [Required, EmailAddress, StringLength(320)]
    public string Email { get; init; } = "";
}

public sealed record ResetPasswordRequest
{
    [Required, EmailAddress, StringLength(320)]
    public string Email { get; init; } = "";

    [Required, StringLength(128, MinimumLength = 32)]
    public string Token { get; init; } = "";

    [Required, StringLength(128, MinimumLength = 12)]
    public string NewPassword { get; init; } = "";
}

public sealed record LoginRequest
{
    [Required, EmailAddress, StringLength(320)]
    public string Email { get; init; } = "";

    [Required, StringLength(256, MinimumLength = 1)]
    public string Password { get; init; } = "";

    [Required]
    public string Role { get; init; } = "";
}

public sealed record CurrentUserResponse(
    string Id,
    string FullName,
    string Email,
    string Role,
    Guid? ZoneId,
    string? ZoneName);
