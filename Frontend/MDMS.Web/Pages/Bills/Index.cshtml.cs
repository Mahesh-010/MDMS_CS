using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Bills;

public sealed class IndexModel : PageModel
{
    private const int PageSize = 5;

    public string Status { get; private set; } = "All";
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; }
    public int TotalCount { get; private set; }
    public IReadOnlyList<BillRecord> Bills { get; private set; } = [];

    public void OnGet(string? status, int currentPage = 1)
    {
        Status = status is "Paid" or "Due" or "Overdue" ? status : "All";
        var filteredBills = EndUserDemoData.Bills
            .Where(bill => Status == "All" || bill.Status == Status)
            .ToList();

        TotalCount = filteredBills.Count;
        TotalPages = Math.Max(1, (int)Math.Ceiling(filteredBills.Count / (double)PageSize));
        CurrentPage = Math.Clamp(currentPage, 1, TotalPages);
        Bills = filteredBills.Skip((CurrentPage - 1) * PageSize).Take(PageSize).ToArray();
    }
}
