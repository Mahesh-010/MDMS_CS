namespace MDMS.Web.Models;

/// <summary>JSON shape returned by paged MDMS API endpoints.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
