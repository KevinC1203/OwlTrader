using FubonNeo.Sdk;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;
using DomainOrder = QuantTrading.Domain.Order;
using DomainOrderType = QuantTrading.Domain.OrderType;
using DomainTimeInForce = QuantTrading.Domain.TimeInForce;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoOrderCodecTests
{
    private static readonly string InstrumentsPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));

    [Fact]
    public void REQ002_H2_SessionOverride_OptionUsesOptionNight()
    {
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var result = FubonNeoFutOptSessionResolver.Resolve(
            new InstrumentId("TXO-202612-C-18000"),
            new DateTime(2026, 12, 10, 20, 0, 0),
            specs,
            FubonSessionOverrideKind.Night);

        Assert.True(result.Accepted);
        Assert.Equal(FutOptMarketType.OptionNight, result.MarketType);
    }

    [Fact]
    public void REQ002_H3_OutsideAcceptance_RejectsWithoutOverride()
    {
        var specs = TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath);
        var result = FubonNeoFutOptSessionResolver.Resolve(
            new InstrumentId("TX-202612"),
            new DateTime(2026, 12, 10, 6, 0, 0),
            specs,
            FubonSessionOverrideKind.Auto);

        Assert.False(result.Accepted);
        Assert.NotNull(result.RejectionMessage);
    }

}