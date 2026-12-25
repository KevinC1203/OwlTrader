namespace QuantTrading.Strategy;

using QuantTrading.Domain;

public sealed class BarSeries
{
    private readonly IReadOnlyList<Bar> _bars;
    private int _currentIndex = -1;

    internal BarSeries(IReadOnlyList<Bar> bars) => _bars = bars ?? throw new ArgumentNullException(nameof(bars));

    internal void SetCurrentIndex(int index) => _currentIndex = index;

    public int CurrentBar => Math.Max(_currentIndex, -1);

    public int Count => _currentIndex < 0 ? 0 : _currentIndex + 1;

    public decimal Close(int barsAgo) => GetBar(barsAgo).Close.Value;

    public decimal Open(int barsAgo) => GetBar(barsAgo).Open.Value;

    public decimal High(int barsAgo) => GetBar(barsAgo).High.Value;

    public decimal Low(int barsAgo) => GetBar(barsAgo).Low.Value;

    public decimal Volume(int barsAgo) => GetBar(barsAgo).Volume.Value;

    public PriceSeries CloseSeries => PriceSeries.Close(this);

    public PriceSeries OpenSeries => PriceSeries.Open(this);

    public PriceSeries HighSeries => PriceSeries.High(this);

    public PriceSeries LowSeries => PriceSeries.Low(this);

    public PriceSeries VolumeSeries => PriceSeries.Volume(this);

    public DateTimeOffset Time(int barsAgo)
    {
        var bar = GetBar(barsAgo);
        var seconds = bar.EndTimestamp.Value / 1_000_000_000L;
        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    internal Bar BarAtIndex(int index) => _bars[index];

    internal int FindLatestIndexAtOrBefore(UtcNanoseconds endInclusive)
    {
        var index = -1;
        for (var i = 0; i < _bars.Count; i++)
        {
            if (_bars[i].EndTimestamp.Value <= endInclusive.Value)
            {
                index = i;
            }
            else
            {
                break;
            }
        }

        return index;
    }

    private Bar GetBar(int barsAgo)
    {
        if (barsAgo < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(barsAgo));
        }

        var index = _currentIndex - barsAgo;
        if (index < 0 || index >= _bars.Count)
        {
            throw new InvalidOperationException("Not enough bars for the requested lookback.");
        }

        return _bars[index];
    }
}