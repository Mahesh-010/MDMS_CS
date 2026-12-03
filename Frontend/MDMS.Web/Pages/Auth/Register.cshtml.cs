using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Auth;

public sealed class RegisterModel(
    IHttpClientFactory httpClientFactory,
    ILogger<RegisterModel> logger) : PageModel
{
    [BindProperty]
    public RegisterInput Input { get; set; } = new();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/register")
        {
            Content = JsonContent.Create(new
            {
                Input.FullName,
                Input.Email,
                Input.Password
            })
        };

        HttpResponseMessage response;
        try
        {
            response = await httpClientFactory.CreateClient("MdmsApi")
                .SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not be reached during registration.");
            ModelState.AddModelError(string.Empty, "Registration is temporarily unavailable. Please try again later.");
            return Page();
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                ModelState.AddModelError(string.Empty, "An account with that email already exists. Sign in instead.");
                return Page();
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The MDMS API returned {StatusCode} during registration.", response.StatusCode);
                ModelState.AddModelError(string.Empty, "Registration is temporarily unavailable. Please try again later.");
                return Page();
            }

            LoginResponse? login;
            try
            {
                login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken);
            }
            catch (JsonException exception)
            {
                logger.LogError(exception, "The MDMS API returned an invalid registration response.");
                ModelState.AddModelError(string.Empty, "Registration is temporarily unavailable. Please try again later.");
                return Page();
            }

            if (login is null
                || string.IsNullOrWhiteSpace(login.AccessToken)
                || !string.Equals(login.Role, "EndUser", StringComparison.Ordinal)
                || login.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            {
                logger.LogError("The MDMS API returned incomplete or inconsistent registration data.");
                ModelState.AddModelError(string.Empty, "Registration is temporarily unavailable. Please try again later.");
                return Page();
            }

            var claims = new[]
            {
                new Claim(ClaimTypes.Name, login.FullName),
                new Claim(ClaimTypes.Email, login.Email),
                new Claim(ClaimTypes.Role, login.Role),
                new Claim("mdms:access_token", login.AccessToken)
            };
            var identity = new ClaimsIdentity(
                claims,
                CookieAuthenticationDefaults.AuthenticationScheme,
                ClaimTypes.Name,
                ClaimTypes.Role);

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identity),
                new AuthenticationProperties { ExpiresUtc = login.ExpiresAtUtc });

            return RedirectToPage("/Index");
        }
    }

    public sealed class RegisterInput
    {
        [Required, StringLength(160, MinimumLength = 2)]
        public string FullName { get; set; } = "";

        [Required, EmailAddress, StringLength(320)]
        public string Email { get; set; } = "";

        [Required, StringLength(128, MinimumLength = 12)]
        public string Password { get; set; } = "";

        [Required, Compare(nameof(Password))]
        public string ConfirmPassword { get; set; } = "";
    }

    private sealed record LoginResponse(
        string AccessToken,
        string FullName,
        string Email,
        string Role,
        DateTimeOffset ExpiresAtUtc);
}
