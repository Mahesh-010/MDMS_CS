namespace MDMS.Web.Models;

public sealed record DataTableRow(string FilterValue, IReadOnlyList<object> Cells);

public sealed record DataTableViewModel(
    IReadOnlyList<string> Headers,
    IReadOnlyList<DataTableRow> Rows);

public sealed record PaginationViewModel(
    string PagePath,
    int CurrentPage,
    int TotalPages,
    int TotalCount,
    int PageSize,
    string ItemName = "items",
    IReadOnlyDictionary<string, string>? Filters = null)
{
    public Dictionary<string, string> RouteValues(int page)
    {
        var values = Filters is null ? new Dictionary<string, string>() : new Dictionary<string, string>(Filters);
        values["page"] = page.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return values;
    }
}
