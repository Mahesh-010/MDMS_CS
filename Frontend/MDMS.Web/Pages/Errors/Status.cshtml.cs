using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Errors;

public sealed class StatusModel : PageModel
{
    public int ErrorStatusCode { get; private set; }

    public string Title => ErrorStatusCode == 404 ? "Page not found" : "Something went wrong";
    public string Message => ErrorStatusCode == 404
        ? "We couldn't find the page you're looking for. It may have moved or no longer exists."
        : "We're having trouble completing your request. Please try again in a little while.";

    public void OnGet(int statusCode)
    {
        ErrorStatusCode = statusCode;
        Response.StatusCode = statusCode;
    }
}
