namespace MDMS.Domain.Entities;

public sealed class BillDay
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BillId { get; set; }
    public Bill Bill { get; set; } = null!;
    public DateOnly ReadingDate { get; set; }
    public decimal ReadingValue { get; set; }
    public decimal ConsumptionKwh { get; set; }
    public decimal CostInr { get; set; }
}
