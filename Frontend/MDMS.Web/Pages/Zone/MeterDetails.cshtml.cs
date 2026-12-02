using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class MeterDetailsModel : PageModel
{
    public ZoneMeterRecord? Meter { get; private set; }
    public IReadOnlyList<ZoneUsageRecord> Readings { get; private set; } = [];

    public IActionResult OnGet(string id)
    {
        Meter = ZoneDemoData.Meters.FirstOrDefault(meter => meter.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (Meter is null)
        {
            return NotFound();
        }

        Readings = ZoneDemoData.UsageFor(Meter.Id);
        return Page();
    }
}
