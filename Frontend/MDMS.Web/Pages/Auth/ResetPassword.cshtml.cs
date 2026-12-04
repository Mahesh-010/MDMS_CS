using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Auth;

public sealed class ResetPasswordModel(
    IHttpClientFactory httpClientFactory,
    ILogger<ResetPasswordModel> logger) : PageModel
{
    [BindProperty]
    public ResetPasswordInput Input { get; set; } = new();

    public void OnGet(string? email, string? token)
    {
        SetSensitivePageHeaders();
        Input.Email = email ?? "";
        Input.Token = token ?? "";
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        SetSensitivePageHeaders();
        if (!ModelState.IsValid)
        {
            return Page();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/reset-password")
        {
            Content = JsonContent.Create(new
            {
                Input.Email,
                Input.Token,
                Input.NewPassword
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
            logger.LogError(exception, "The MDMS API could not be reached while applying a password reset.");
            ModelState.AddModelError(string.Empty, "Password reset is temporarily unavailable. Please try again later.");
            return Page();
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                ModelState.AddModelError(string.Empty, "This reset link is invalid or expired. Request a new one.");
                return Page();
            }

            if (response.StatusCode != HttpStatusCode.NoContent)
            {
                logger.LogWarning("The MDMS API returned {StatusCode} while applying a password reset.", response.StatusCode);
                ModelState.AddModelError(string.Empty, "Password reset is temporarily unavailable. Please try again later.");
                return Page();
            }
        }

        return RedirectToPage("/Auth/PasswordUpdated");
    }

    public sealed class ResetPasswordInput
    {
        [Required, EmailAddress, StringLength(320)]
        public string Email { get; set; } = "";

        [Required, StringLength(128, MinimumLength = 32)]
        public string Token { get; set; } = "";

        [Required, StringLength(128, MinimumLength = 12)]
        public string NewPassword { get; set; } = "";

        [Required, Compare(nameof(NewPassword))]
        public string ConfirmPassword { get; set; } = "";
    }

    private void SetSensitivePageHeaders()
    {
        Response.Headers["Cache-Control"] = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}
