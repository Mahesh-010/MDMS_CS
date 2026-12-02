namespace MDMS.Web.Models;

public sealed record DataTableRow(string FilterValue, IReadOnlyList<string> Cells);

public sealed record DataTableViewModel(
    IReadOnlyList<string> Headers,
    IReadOnlyList<DataTableRow> Rows);

public sealed record PaginationViewModel(
    string PagePath,
    string Status,
    int CurrentPage,
    int TotalPages,
    int TotalCount,
    int PageSize);
