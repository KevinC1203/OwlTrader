namespace QuantTrading.Strategy;

public interface ISeries<out T>
{
    T this[int barsAgo] { get; }
}

/// <summary>Bar OHLCV values addressable as <c>Close[0]</c> with implicit conversion to current value.</summary>
public readonly struct PriceSeries : ISeries<double>
{
    private readonly BarSeries _bars;
    private readonly Func<BarSeries, int, decimal> _selector;

    internal PriceSeries(BarSeries bars, Func<BarSeries, int, decimal> selector)
    {
        _bars = bars;
        _selector = selector;
    }

    public double this[int barsAgo] => (double)_selector(_bars, barsAgo);

    public static implicit operator double(PriceSeries series) => series[0];

    internal static PriceSeries Close(BarSeries bars) =>
        new(bars, static (b, i) => b.Close(i));

    internal static PriceSeries Open(BarSeries bars) =>
        new(bars, static (b, i) => b.Open(i));

    internal static PriceSeries High(BarSeries bars) =>
        new(bars, static (b, i) => b.High(i));

    internal static PriceSeries Low(BarSeries bars) =>
        new(bars, static (b, i) => b.Low(i));

    internal static PriceSeries Volume(BarSeries bars) =>
        new(bars, static (b, i) => b.Volume(i));
}

/// <summary>Indicator values at any <c>barsAgo</c> offset; implicitly converts to the current value.</summary>
public readonly struct IndicatorSeries : ISeries<double>
{
    private readonly Func<int, double> _valueAt;

    internal IndicatorSeries(Func<int, double> valueAt) => _valueAt = valueAt;

    public double this[int barsAgo] => _valueAt(barsAgo);

    public static implicit operator double(IndicatorSeries series) => series[0];
}