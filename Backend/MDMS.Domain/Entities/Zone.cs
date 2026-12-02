
namespace MDMS.Domain.Entities;

public class Zone
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;

    public string Pincode { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public int? AssignedAdminId { get; set; }

    public bool IsActive { get; set; } = true;
}
