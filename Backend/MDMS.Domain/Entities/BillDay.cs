
namespace MDMS.Domain.Entities;

public class BillDay
{
    public int Id { get; set; }

    public int BillId { get; set; }

    public DateTime ReadingDate { get; set; }

    public decimal ReadingValue { get; set; }

    public decimal Consumption { get; set; }

    public decimal Cost { get; set; }
}
