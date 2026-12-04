using System.Net;

namespace MDMS.Web.Services.ApiClient;

public sealed class ApiClientException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
