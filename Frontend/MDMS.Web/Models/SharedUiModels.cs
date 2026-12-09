using Microsoft.AspNetCore.Html;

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
        // "page" is reserved by Razor Pages for the page route itself. Using
        // it as a route-data key can bind the page path (for example
        // "/Enterprise/Users") to an integer handler parameter.
        values["pageNumber"] = page.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return values;
    }
}

public sealed record FormFieldViewModel(
    string Id,
    string Name,
    string Label,
    string Value = "",
    string Type = "text",
    string? Placeholder = null,
    bool Required = false,
    string? Autocomplete = null,
    string? HelpText = null,
    string? Error = null);

public sealed record SelectFieldViewModel(
    string Id,
    string Name,
    string Label,
    IReadOnlyList<SelectOptionViewModel> Options,
    string? Value = null,
    bool Required = false,
    string? Error = null);

public sealed record SelectOptionViewModel(string Value, string Label);

public sealed record ToggleFieldViewModel(
    string Id,
    string Name,
    string Label,
    bool Checked = false,
    string Value = "true",
    string? HelpText = null);

public sealed record TabLinkViewModel(string Label, string Href, bool Active);

public sealed record TabsViewModel(string Label, IReadOnlyList<TabLinkViewModel> Tabs);

public sealed record ModalViewModel(
    string Id,
    string Title,
    string? Description,
    IHtmlContent Content,
    string CloseLabel = "Close",
    bool Open = false);

public sealed record CustomerEditFormViewModel(
    Guid CustomerId,
    string FullName,
    string? Error,
    string Search,
    string NameFilter,
    string EmailFilter,
    string StatusFilter,
    int Page);
