using System.ComponentModel.DataAnnotations;
using MDMS.Application.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MDMS.API.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IAuthService authentication) : ControllerBase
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
}

public sealed class LoginRequest
{
    [Required, EmailAddress, StringLength(320)]
    public string Email { get; init; } = "";

    [Required, StringLength(256, MinimumLength = 1)]
    public string Password { get; init; } = "";

    [Required]
    public string Role { get; init; } = "";
}

