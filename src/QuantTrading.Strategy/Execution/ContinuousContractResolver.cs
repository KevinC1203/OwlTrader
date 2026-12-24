namespace QuantTrading.Strategy.Execution;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class ContinuousContractResolver
{
    private readonly TaifexContractRollover _rollover;
    private readonly TaifexOutrightInstrumentResolver _outright;
    private readonly int _rolloverDaysOverride;

    public ContinuousContractResolver(
        TaifexContractRollover rollover,
        int rolloverDaysBeforeSettlement)
    {
        _rollover = rollover;
        _outright = new TaifexOutrightInstrumentResolver(rollover);
        _rolloverDaysOverride = rolloverDaysBeforeSettlement;
    }

    public InstrumentId ResolveContinuous(string continuousSymbol, DateOnly tradingDay)
    {
        var product = MapToProductCode(continuousSymbol);
        return _outright.ResolveOutright(new InstrumentId(product), tradingDay);
    }

    public static string MapToProductCode(string symbol)
    {
        var s = symbol.Trim().ToUpperInvariant();
        return s switch
        {
            "TXF1" or "TXF" or "TX" => "TX",
            "MXF1" or "MXF" or "MTX" => "MTX",
            "TMF1" or "TMF" => "TMF",
            _ when s.Length > 1 && char.IsDigit(s[^1]) => s[..^1],
            _ => s,
        };
    }
}