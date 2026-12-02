using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class ReportsModel : PageModel
{
    public string? MeterId { get; private set; }
    public string Period { get; private set; } = "week";
    public ZoneMeterRecord? Meter { get; private set; }
    public IReadOnlyList<ZoneUsageRecord> Series { get; private set; } = [];

    public void OnGet(string? meterId, string? period)
    {
        MeterId = meterId;
        Meter = ZoneDemoData.Meters.FirstOrDefault(item => item.Id == meterId);
        Period = period is "month" or "quarter" ? period : "week";
        var source = Meter is null ? ZoneDemoData.WeeklyUsage : ZoneDemoData.UsageFor(Meter.Id);
        Series = Period == "week"
            ? source
            : Period == "month" ? ZoneDemoData.MonthlyUsage
            : ZoneDemoData.MonthlyUsage.Select(item => item with { Current = item.Current * 3, Previous = item.Previous * 3 }).ToArray();
    }
}
