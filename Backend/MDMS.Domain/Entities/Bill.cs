namespace MDMS.Domain.Entities;

public sealed class Bill
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MeterId { get; set; }
    public Meter Meter { get; set; } = null!;
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public DateOnly DueDate { get; set; }
    public DateOnly? PaidOn { get; set; }
    public decimal AmountInr { get; set; }
    public string Status { get; set; } = "Pending";
    public ICollection<BillDay> Days { get; set; } = new List<BillDay>();
}
