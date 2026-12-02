using System.ComponentModel.DataAnnotations;
using MDMS.Web.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MDMS.Web.Pages.Zone;

public sealed class MetersModel : PageModel
{
    private const int PageSize = 5;

    [BindProperty]
    [Required, StringLength(20, MinimumLength = 4)]
    public string NewMeterId { get; set; } = "";

    [BindProperty]
    [Required]
    public string OwnerId { get; set; } = "";

    [BindProperty]
    [Required, StringLength(120, MinimumLength = 5)]
    public string Address { get; set; } = "";

    public string Search { get; private set; } = "";
    public string Status { get; private set; } = "All";
    public int CurrentPage { get; private set; } = 1;
    public int TotalPages { get; private set; }
    public int TotalCount { get; private set; }
    public bool ShowAddForm { get; private set; }
    public string? PreviewNotice { get; private set; }
    public IReadOnlyList<ZoneMeterRecord> Meters { get; private set; } = [];

    public void OnGet(string? search, string? status, int currentPage = 1, bool add = false)
    {
        LoadMeters(search, status, currentPage);
        ShowAddForm = add;
    }

    public void OnPostPreviewAdd()
    {
        ShowAddForm = true;
        if (ModelState.IsValid)
        {
            PreviewNotice = "The meter form is valid. New records are not saved in this read-only preview.";
        }
        LoadMeters(null, null, 1);
    }

    private void LoadMeters(string? search, string? status, int currentPage)
    {
        Search = search?.Trim() ?? "";
        Status = status is "Active" or "Deactivated" or "Pending" ? status : "All";
        var matches = ZoneDemoData.Meters
            .Where(meter => Status == "All" || meter.Status == Status)
            .Where(meter => Search.Length == 0
                || meter.Id.Contains(Search, StringComparison.OrdinalIgnoreCase)
                || meter.Owner.Contains(Search, StringComparison.OrdinalIgnoreCase)
                || meter.Address.Contains(Search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(meter => meter.Id)
            .ToArray();
        TotalCount = matches.Length;
        TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)PageSize));
        CurrentPage = Math.Clamp(currentPage, 1, TotalPages);
        Meters = matches.Skip((CurrentPage - 1) * PageSize).Take(PageSize).ToArray();
    }
}
