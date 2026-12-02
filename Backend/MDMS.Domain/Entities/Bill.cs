
namespace MDMS.Domain.Entities;

public class Bill
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    public DateTime BillingMonth { get; set; }

    public decimal TotalAmount { get; set; }

    public DateTime DueDate { get; set; }

    public string Status { get; set; } = "Pending";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
