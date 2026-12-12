namespace QuantTrading.TradingCalendar;

using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class TaifexOutrightInstrumentResolver : IOutrightInstrumentResolver
{
    private readonly TaifexContractRollover _rollover;

    public TaifexOutrightInstrumentResolver(TaifexContractRollover rollover) =>
        _rollover = rollover;

    public InstrumentId ResolveOutright(InstrumentId logicalInstrumentId, DateOnly tradingDay)
    {
        var value = logicalInstrumentId.Value;
        var dash = value.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && dash < value.Length - 1)
        {
            return logicalInstrumentId;
        }

        var colon = value.IndexOf(':', StringComparison.Ordinal);
        string product;
        string? embeddedExpiry = null;
        if (colon > 0)
        {
            product = value[..colon];
            embeddedExpiry = value[(colon + 1)..];
        }
        else
        {
            product = value;
        }

        var expiry = embeddedExpiry ?? _rollover.SelectFrontMonthExpiry(product, tradingDay)
            ?? throw new InvalidOperationException(
                $"No outright contract available for {product} on trading day {tradingDay:yyyy-MM-dd}.");
        return new InstrumentId($"{product}-{expiry}");
    }
}