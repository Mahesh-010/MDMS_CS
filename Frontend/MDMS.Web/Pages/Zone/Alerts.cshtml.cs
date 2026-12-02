using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class AlertsModel : PageModel
{
    public string Severity { get; private set; } = "All";
    public string Status { get; private set; } = "All";
    public IReadOnlyList<ZoneAlertRecord> Alerts { get; private set; } = [];

    public void OnGet(string? severity, string? status)
    {
        Severity = severity is "Critical" or "Warning" or "Info" ? severity : "All";
        Status = status is "Open" or "Investigating" or "Resolved" ? status : "All";
        Alerts = ZoneDemoData.Alerts
            .Where(alert => Severity == "All" || alert.Severity == Severity)
            .Where(alert => Status == "All" || alert.Status == Status)
            .OrderByDescending(alert => alert.CreatedAt)
            .ToArray();
    }
}
