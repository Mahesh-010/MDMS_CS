using System.Net;
using System.Text;
using MDMS.Web.Services.ApiClient;

namespace MDMS.Tests;

public sealed class ApiResponseReaderTests
{
    [Fact]
    public async Task EmptyUnauthorizedResponseBecomesUnauthorizedClientException()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new ByteArrayContent([])
        };

        var exception = await Assert.ThrowsAsync<ApiClientException>(
            () => ApiResponseReader.EnsureSuccessAsync(response, CancellationToken.None));

        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
        Assert.Equal("Your session has expired.", exception.Message);
    }

    [Fact]
    public async Task MessageErrorShapeIsPreserved()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("{\"message\":\"Choose a valid status.\"}", Encoding.UTF8, "application/json")
        };

        var exception = await Assert.ThrowsAsync<ApiClientException>(
            () => ApiResponseReader.EnsureSuccessAsync(response, CancellationToken.None));

        Assert.Equal("Choose a valid status.", exception.Message);
    }
}
