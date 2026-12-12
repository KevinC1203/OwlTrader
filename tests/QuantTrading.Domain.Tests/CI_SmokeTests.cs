namespace QuantTrading.Domain.Tests;

public sealed class CI_SmokeTests
{
    [Fact]
    public void CI_Smoke_Price_value_type_round_trips_decimal()
    {
        const decimal raw = 12345.5m;
        var price = new QuantTrading.Domain.Price(raw);
        Assert.Equal(raw, price.Value);
    }
}