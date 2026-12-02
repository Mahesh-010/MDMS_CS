using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class DashboardModel : PageModel
{
    public string Range { get; private set; } = "week";
    public IReadOnlyList<ZoneUsageRecord> Usage { get; private set; } = [];

    public void OnGet(string? range)
    {
        Range = range == "month" ? "month" : "week";
        Usage = Range == "month" ? ZoneDemoData.MonthlyUsage : ZoneDemoData.WeeklyUsage;
    }
}
