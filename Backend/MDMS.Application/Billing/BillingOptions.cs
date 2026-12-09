namespace MDMS.Application.Billing;

public sealed class BillingOptions
{
    public const string SectionName = "Billing";

    public decimal RatePerKwhInr { get; set; } = 5m;
}

public sealed record BillingCalculation(decimal OpeningReading, decimal ClosingReading, decimal ConsumptionKwh, decimal RatePerKwhInr, decimal AmountInr);

public interface IBillingCalculator
{
    BillingCalculation Calculate(decimal openingReading, decimal closingReading, decimal ratePerKwhInr);
}

public sealed class FixedTariffBillingCalculator : IBillingCalculator
{
    public BillingCalculation Calculate(decimal openingReading, decimal closingReading, decimal ratePerKwhInr)
    {
        if (openingReading < 0m || closingReading < 0m)
            throw new ArgumentOutOfRangeException(nameof(openingReading), "Meter readings cannot be negative.");
        if (closingReading < openingReading)
            throw new ArgumentException("The closing reading cannot be lower than the opening reading.");
        if (ratePerKwhInr <= 0m)
            throw new ArgumentOutOfRangeException(nameof(ratePerKwhInr), "The tariff must be greater than zero.");

        var consumption = closingReading - openingReading;
        return new BillingCalculation(openingReading, closingReading, consumption, ratePerKwhInr, consumption * ratePerKwhInr);
    }
}
