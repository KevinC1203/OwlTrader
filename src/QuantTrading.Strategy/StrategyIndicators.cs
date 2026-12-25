namespace QuantTrading.Strategy;

public static partial class StrategyIndicators
{
    public static double SMA(Func<int, decimal> series, int length)
    {
        if (length <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        double sum = 0;
        for (var i = 0; i < length; i++)
        {
            sum += (double)series(i);
        }

        return sum / length;
    }

    public static double EMA(Func<int, decimal> series, int length)
    {
        if (length <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        var k = 2.0 / (length + 1);
        var ema = (double)series(length - 1);
        for (var i = length - 2; i >= 0; i--)
        {
            ema = ((double)series(i) * k) + (ema * (1 - k));
        }

        return ema;
    }

    public static double Highest(Func<int, decimal> series, int length)
    {
        double max = double.MinValue;
        for (var i = 0; i < length; i++)
        {
            max = Math.Max(max, (double)series(i));
        }

        return max;
    }

    public static double Lowest(Func<int, decimal> series, int length)
    {
        double min = double.MaxValue;
        for (var i = 0; i < length; i++)
        {
            min = Math.Min(min, (double)series(i));
        }

        return min;
    }

    public static double ATR(BarSeries data, int length)
    {
        if (data.Count < length + 1)
        {
            return 0;
        }

        double sum = 0;
        for (var i = 0; i < length; i++)
        {
            var high = (double)data.High(i);
            var low = (double)data.Low(i);
            var prevClose = (double)data.Close(i + 1);
            var tr = Math.Max(high - low, Math.Max(Math.Abs(high - prevClose), Math.Abs(low - prevClose)));
            sum += tr;
        }

        return sum / length;
    }

    public static double ATRAt(BarSeries data, int length, int barsAgo)
    {
        if (length <= 0 || data.Count < length + 1 + barsAgo)
        {
            return 0;
        }

        double sum = 0;
        for (var i = 0; i < length; i++)
        {
            var offset = barsAgo + i;
            var high = (double)data.High(offset);
            var low = (double)data.Low(offset);
            var prevClose = (double)data.Close(offset + 1);
            var tr = Math.Max(high - low, Math.Max(Math.Abs(high - prevClose), Math.Abs(low - prevClose)));
            sum += tr;
        }

        return sum / length;
    }

    public static bool CrossOver(double seriesA, double seriesAPrevious, double seriesB, double seriesBPrevious) =>
        seriesAPrevious <= seriesBPrevious && seriesA > seriesB;

    public static bool CrossUnder(double seriesA, double seriesAPrevious, double seriesB, double seriesBPrevious) =>
        seriesAPrevious >= seriesBPrevious && seriesA < seriesB;
}