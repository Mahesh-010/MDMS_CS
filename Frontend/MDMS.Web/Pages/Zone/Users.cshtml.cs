using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class UsersModel : PageModel
{
    public string Search { get; private set; } = "";
    public string? SelectedUserId { get; private set; }
    public IReadOnlyList<ZoneCustomerRecord> Customers { get; private set; } = [];
    public ZoneCustomerRecord? SelectedCustomer { get; private set; }
    public IReadOnlyList<ZoneMeterRecord> CustomerMeters { get; private set; } = [];

    public void OnGet(string? search, string? userId)
    {
        Search = search?.Trim() ?? "";
        SelectedUserId = userId;
        Customers = ZoneDemoData.Customers
            .Where(customer => Search.Length == 0
                || customer.Id.Contains(Search, StringComparison.OrdinalIgnoreCase)
                || customer.Name.Contains(Search, StringComparison.OrdinalIgnoreCase)
                || customer.Email.Contains(Search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(customer => customer.Name)
            .ToArray();
        SelectedCustomer = ZoneDemoData.Customers.FirstOrDefault(customer => customer.Id == SelectedUserId);
        CustomerMeters = SelectedCustomer is null
            ? []
            : ZoneDemoData.Meters.Where(meter => meter.OwnerId == SelectedCustomer.Id).ToArray();
    }
}
