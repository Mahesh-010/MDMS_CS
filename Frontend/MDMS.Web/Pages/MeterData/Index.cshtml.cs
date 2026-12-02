using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.MeterData;

public sealed class IndexModel : PageModel
{
    public int Months { get; private set; } = 12;
    public IReadOnlyList<int> Consumption { get; private set; } = [];
    public DataTableViewModel Readings { get; private set; } = new([], []);

    public void OnGet(int months = 12)
    {
        Months = months == 6 ? 6 : 12;
        Consumption = EndUserDemoData.MonthlyConsumption.TakeLast(Months).ToArray();
        Readings = new(
            ["DATE & TIME", "METER", "READING", "USAGE", "STATUS"],
            EndUserDemoData.MeterReadings
                .Select(reading => new DataTableRow(
                    reading.Date.ToString("yyyy-MM-dd"),
                    [
                        reading.Date == new DateOnly(2026, 12, 2)
                            ? "Dec 02, 2026 · 8:42 AM"
                            : $"{reading.Date.ToString("MMM dd, yyyy")} · 8:40 AM",
                        reading.MeterNumber,
                        reading.Reading,
                        reading.Usage,
                        "Online"
                    ]))
                .ToArray());
    }
}
