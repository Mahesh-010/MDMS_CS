using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Auth;

public sealed class ForgotPasswordModel(
    IHttpClientFactory httpClientFactory,
    ILogger<ForgotPasswordModel> logger) : PageModel
{
    [BindProperty]
    public ForgotPasswordInput Input { get; set; } = new();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/forgot-password")
        {
            Content = JsonContent.Create(new { Input.Email })
        };

        HttpResponseMessage response;
        try
        {
            response = await httpClientFactory.CreateClient("MdmsApi")
                .SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not be reached during password reset.");
            ModelState.AddModelError(string.Empty, "Password recovery is temporarily unavailable. Please try again later.");
            return Page();
        }

        using (response)
        {
            if (response.StatusCode != HttpStatusCode.Accepted)
            {
                logger.LogWarning("The MDMS API returned {StatusCode} during password reset.", response.StatusCode);
                ModelState.AddModelError(string.Empty, "Password recovery is temporarily unavailable. Please try again later.");
                return Page();
            }
        }

        return RedirectToPage("/Auth/CheckYourEmail");
    }

    public sealed class ForgotPasswordInput
    {
        [Required, EmailAddress, StringLength(320)]
        public string Email { get; set; } = "";
    }
}
