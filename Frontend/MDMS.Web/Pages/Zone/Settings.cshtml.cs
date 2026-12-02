using System.ComponentModel.DataAnnotations;
using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class SettingsModel : PageModel
{
    [BindProperty, Range(1, 100000)]
    public int HighConsumptionKwh { get; set; }

    [BindProperty, Range(0, 100000)]
    public int LowConsumptionKwh { get; set; }

    [BindProperty, Range(1, 168)]
    public int ReadingFrequencyHours { get; set; }

    [BindProperty, Range(1, 365)]
    public int InactiveMeterDays { get; set; }

    [BindProperty]
    public bool EmailNotifications { get; set; }

    [BindProperty]
    public bool SmsNotifications { get; set; }

    public string? PreviewNotice { get; private set; }

    public void OnGet()
    {
        LoadPreviewSettings();
    }

    public void OnPostValidate()
    {
        if (ModelState.IsValid)
        {
            PreviewNotice = "Settings are valid. Changes are not saved in this read-only preview.";
        }
    }

    private void LoadPreviewSettings()
    {
        HighConsumptionKwh = ZoneDemoData.Settings.HighConsumptionKwh;
        LowConsumptionKwh = ZoneDemoData.Settings.LowConsumptionKwh;
        ReadingFrequencyHours = ZoneDemoData.Settings.ReadingFrequencyHours;
        InactiveMeterDays = ZoneDemoData.Settings.InactiveMeterDays;
        EmailNotifications = ZoneDemoData.Settings.EmailNotifications;
        SmsNotifications = ZoneDemoData.Settings.SmsNotifications;
    }
}
