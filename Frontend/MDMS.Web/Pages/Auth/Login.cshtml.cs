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

public sealed class LoginModel(
    IHttpClientFactory httpClientFactory,
    ILogger<LoginModel> logger) : PageModel
{
    [BindProperty]
    public LoginInput Input { get; set; } = new();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                Input.Email,
                Input.Password,
                Input.Role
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
            logger.LogError(exception, "The MDMS API could not be reached during sign-in.");
            ModelState.AddModelError(string.Empty, "Sign-in is temporarily unavailable. Please try again later.");
            return Page();
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                ModelState.AddModelError(string.Empty, "Email, password, or account type is incorrect.");
                return Page();
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The MDMS API returned {StatusCode} during sign-in.", response.StatusCode);
                ModelState.AddModelError(string.Empty, "Sign-in is temporarily unavailable. Please try again later.");
                return Page();
            }

            LoginResponse? login;
            try
            {
                login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken);
            }
            catch (JsonException exception)
            {
                logger.LogError(exception, "The MDMS API returned an invalid sign-in response.");
                ModelState.AddModelError(string.Empty, "Sign-in is temporarily unavailable. Please try again later.");
                return Page();
            }

            if (login is null
                || string.IsNullOrWhiteSpace(login.AccessToken)
                || !string.Equals(login.Role, Input.Role, StringComparison.Ordinal)
                || login.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            {
                logger.LogError("The MDMS API returned incomplete or inconsistent sign-in data.");
                ModelState.AddModelError(string.Empty, "Sign-in is temporarily unavailable. Please try again later.");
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
                new AuthenticationProperties
                {
                    IsPersistent = Input.RememberMe,
                    ExpiresUtc = login.ExpiresAtUtc
                });

            return RedirectToPage(login.Role switch
            {
                "EndUser" => "/Index",
                "ZoneAdmin" => "/Zone/Dashboard",
                "EnterpriseAdmin" => "/Enterprise/Dashboard",
                _ => throw new InvalidOperationException("The MDMS API returned an unsupported account role.")
            });
        }
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToPage();
    }

    public sealed class LoginInput
    {
        [Required, EmailAddress, StringLength(320)]
        public string Email { get; set; } = "";

        [Required, StringLength(256, MinimumLength = 1)]
        public string Password { get; set; } = "";

        [Required, RegularExpression("^(EndUser|ZoneAdmin|EnterpriseAdmin)$")]
        public string Role { get; set; } = "EndUser";

        public bool RememberMe { get; set; }
    }

    private sealed record LoginResponse(
        string AccessToken,
        string FullName,
        string Email,
        string Role,
        DateTimeOffset ExpiresAtUtc);
}
