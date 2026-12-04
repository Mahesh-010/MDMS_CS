namespace MDMS.Web.Pages.Enterprise;

public sealed class AuditModel(
    IHttpClientFactory httpClientFactory,
    ILogger<AuditModel> logger) : EnterpriseApiPageModel(httpClientFactory, logger)
{
    public IReadOnlyList<AuditEntry> Entries { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Entries = await GetApiAsync<List<AuditEntry>>("api/audit-logs?take=50", cancellationToken) ?? [];
    }

    public sealed record AuditEntry(
        Guid Id,
        Guid? UserId,
        string? UserName,
        string Action,
        string EntityType,
        string EntityId,
        DateTimeOffset OccurredAtUtc);
}
