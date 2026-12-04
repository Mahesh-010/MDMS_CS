using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Enterprise;

public abstract class EnterpriseApiPageModel(
    IHttpClientFactory httpClientFactory,
    ILogger logger) : PageModel
{
    public string? PageError { get; protected set; }

    protected HttpClient CreateApiClient()
    {
        var accessToken = User.FindFirst("mdms:access_token")?.Value;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException("The authenticated session does not contain an API access token.");
        }

        var client = httpClientFactory.CreateClient("MdmsApi");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    protected async Task<T?> GetApiAsync<T>(string route, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            using var client = CreateApiClient();
            using var response = await client.GetAsync(route, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                PageError ??= "Your session has expired. Sign in again to continue.";
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("The MDMS API returned {StatusCode} for {Route}.", response.StatusCode, route);
                PageError ??= "This information is temporarily unavailable.";
                return null;
            }

            var result = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
            if (result is null)
            {
                logger.LogError("The MDMS API returned an empty response for {Route}.", route);
                PageError ??= "This information is temporarily unavailable.";
            }

            return result;
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "The MDMS API could not be reached for {Route}.", route);
            PageError ??= "This information is temporarily unavailable.";
            return null;
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "The MDMS API returned invalid data for {Route}.", route);
            PageError ??= "This information is temporarily unavailable.";
            return null;
        }
    }
}
