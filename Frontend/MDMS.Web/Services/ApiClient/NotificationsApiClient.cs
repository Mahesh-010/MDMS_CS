using System.Net.Http.Json;
using System.Text.Json;

namespace MDMS.Web.Services.ApiClient;

public sealed class NotificationsApiClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<NotificationPage> GetAsync(bool unreadOnly, int take, CancellationToken cancellationToken = default)
    {
        if (take is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(take));
        var route = $"api/notifications?page=1&pageSize={take}&unread={unreadOnly.ToString().ToLowerInvariant()}";
        using var response = await httpClient.GetAsync(route, cancellationToken);
        await ApiResponseReader.EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<NotificationPage>(JsonOptions, cancellationToken)
            ?? throw new InvalidDataException("The API returned an empty notifications response.");
    }
}

public sealed record NotificationPage(
    IReadOnlyList<NotificationItem> Items,
    int TotalCount,
    int UnreadCount,
    int Page,
    int PageSize);

public sealed record NotificationItem(
    Guid Id,
    string Title,
    string Message,
    string Type,
    bool IsRead,
    DateTimeOffset CreatedAtUtc,
    string? RelatedEntityType,
    string? RelatedEntityId);
