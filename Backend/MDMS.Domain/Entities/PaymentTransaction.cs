namespace MDMS.Domain.Entities;

public sealed class PaymentTransaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BillId { get; set; }
    public Bill Bill { get; set; } = null!;
    public string ReferenceNumber { get; set; } = "";
    public decimal AmountInr { get; set; }
    public string Method { get; set; } = "UPI";
    public string Status { get; set; } = "Failed";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
