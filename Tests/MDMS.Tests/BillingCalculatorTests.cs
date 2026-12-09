using MDMS.Application.Billing;

namespace MDMS.Tests;

public sealed class BillingCalculatorTests
{
    private readonly IBillingCalculator _calculator = new FixedTariffBillingCalculator();

    [Fact]
    public void CalculatesConsumptionAndAmountFromOpeningAndClosingReadings()
    {
        var result = _calculator.Calculate(1250m, 1400m, 5m);

        Assert.Equal(150m, result.ConsumptionKwh);
        Assert.Equal(750m, result.AmountInr);
    }

    [Fact]
    public void RejectsAClosingReadingLowerThanOpeningReading()
    {
        Assert.Throws<ArgumentException>(() => _calculator.Calculate(1400m, 1250m, 5m));
    }

    [Fact]
    public void RejectsNonPositiveTariff()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _calculator.Calculate(100m, 150m, 0m));
    }
}
