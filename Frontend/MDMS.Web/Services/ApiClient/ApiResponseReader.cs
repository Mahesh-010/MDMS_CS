using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MDMS.Web.Services.ApiClient;

public static class ApiResponseReader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;

        var message = await ReadErrorMessageAsync(response, cancellationToken);
        throw new ApiClientException(response.StatusCode, message);
    }

    private static async Task<string> ReadErrorMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ApiProblem>(JsonOptions, cancellationToken);
            return error?.Detail
                ?? error?.Message
                ?? error?.Title
                ?? $"The API returned {(int)response.StatusCode}.";
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            return response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Your session has expired.",
                HttpStatusCode.Forbidden => "You do not have permission to perform this action.",
                _ => $"The API returned {(int)response.StatusCode}."
            };
        }
    }

    private sealed record ApiProblem(string? Title, string? Detail, string? Message);
}
