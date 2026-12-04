using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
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
    IPasswordResetService passwordResetService) : ControllerBase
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
            return Unauthorized(new { message = "Email, password, or role is incorrect." });
        }

        return Ok(result);
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType<LoginResult>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<LoginResult>> RegisterEndUser(
        RegisterEndUserRequest request,
        CancellationToken cancellationToken)
    {
        var result = await authentication.RegisterEndUserAsync(
            new RegisterEndUserCommand(request.FullName, request.Email, request.Password),
            cancellationToken);
        if (result is null)
        {
            return Conflict(new { message = "An account with that email already exists. Sign in instead." });
        }

        return CreatedAtAction(nameof(GetCurrentUser), result);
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
        var reset = await passwordResetService.ResetAsync(
            request.Email,
            request.Token,
            request.NewPassword,
            cancellationToken);
        return reset
            ? NoContent()
            : BadRequest(new { message = "The password reset link is invalid or has expired. Request a new link." });
    }

    [Authorize]
    [HttpGet("me")]
    public ActionResult<CurrentUserResponse> GetCurrentUser() =>
        Ok(new CurrentUserResponse(
            User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "",
            User.Identity?.Name ?? "",
            User.FindFirstValue(ClaimTypes.Email) ?? "",
            User.FindFirstValue(ClaimTypes.Role) ?? ""));
}

/// <summary>Requests a password reset for an email address.</summary>
public sealed record ForgotPasswordRequest
{
    [Required, EmailAddress, StringLength(320)]
    public string Email { get; init; } = "";
}

/// <summary>Applies a new password using a single-use reset token.</summary>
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

/// <summary>Information needed to register a public End-user account.</summary>
public sealed record RegisterEndUserRequest
{
    [Required, StringLength(160, MinimumLength = 2)]
    public string FullName { get; init; } = "";

    [Required, EmailAddress, StringLength(320)]
    public string Email { get; init; } = "";

    [Required, StringLength(128, MinimumLength = 12)]
    public string Password { get; init; } = "";
}

/// <summary>Identifies the authenticated account without exposing credentials.</summary>
public sealed record CurrentUserResponse(string Id, string FullName, string Email, string Role);
