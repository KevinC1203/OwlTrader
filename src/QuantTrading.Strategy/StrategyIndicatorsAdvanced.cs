namespace QuantTrading.Strategy;

using System.Globalization;

public static partial class StrategyIndicators
{
    private static readonly TimeZoneInfo TaipeiTz = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    public static double StdDev(Func<int, decimal> series, int length) => StdDevAt(series, length, 0);

    public static double StdDevAt(Func<int, decimal> series, int length, int barsAgo)
    {
        if (length <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        var mean = 0d;
        for (var i = 0; i < length; i++)
        {
            mean += (double)series(barsAgo + i);
        }

        mean /= length;
        var varSum = 0d;
        for (var i = 0; i < length; i++)
        {
            var d = (double)series(barsAgo + i) - mean;
            varSum += d * d;
        }

        return Math.Sqrt(varSum / length);
    }

    public static double ROC(Func<int, decimal> series, int period) => ROCAt(series, period, 0);

    public static double ROCAt(Func<int, decimal> series, int period, int barsAgo)
    {
        if (period <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(period));
        }

        var past = (double)series(barsAgo + period);
        if (past == 0)
        {
            return 0;
        }

        var current = (double)series(barsAgo);
        return (current - past) / past * 100d;
    }

    public static double RSI(Func<int, decimal> series, int period) => RSIAt(series, period, 0);

    public static double RSIAt(Func<int, decimal> series, int period, int barsAgo)
    {
        if (period <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(period));
        }

        var seedOffset = barsAgo + period;
        double avgGain = 0;
        double avgLoss = 0;
        for (var i = period; i >= 1; i--)
        {
            var change = (double)series(seedOffset - i) - (double)series(seedOffset - i + 1);
            avgGain += Math.Max(change, 0);
            avgLoss += Math.Max(-change, 0);
        }

        avgGain /= period;
        avgLoss /= period;

        for (var offset = seedOffset - period - 1; offset >= barsAgo; offset--)
        {
            var change = (double)series(offset) - (double)series(offset + 1);
            avgGain = ((avgGain * (period - 1)) + Math.Max(change, 0)) / period;
            avgLoss = ((avgLoss * (period - 1)) + Math.Max(-change, 0)) / period;
        }

        if (avgLoss == 0)
        {
            return avgGain == 0 ? 50 : 100;
        }

        var rs = avgGain / avgLoss;
        return 100d - (100d / (1d + rs));
    }

    public static MacdValue MACD(Func<int, decimal> series, int fastPeriod, int slowPeriod, int signalPeriod) =>
        MACDAt(series, fastPeriod, slowPeriod, signalPeriod, 0);

    public static MacdValue MACDAt(
        Func<int, decimal> series,
        int fastPeriod,
        int slowPeriod,
        int signalPeriod,
        int barsAgo)
    {
        var macdLine = EMAAtOffset(series, fastPeriod, barsAgo) - EMAAtOffset(series, slowPeriod, barsAgo);
        var signal = ComputeMacdSignal(series, fastPeriod, slowPeriod, signalPeriod, barsAgo);
        return new MacdValue(macdLine, signal, macdLine - signal);
    }

    private static double ComputeMacdSignal(
        Func<int, decimal> series,
        int fastPeriod,
        int slowPeriod,
        int signalPeriod,
        int barsAgo)
    {
        var macdValues = new double[signalPeriod];
        for (var i = 0; i < signalPeriod; i++)
        {
            var offset = barsAgo + signalPeriod - 1 - i;
            macdValues[i] = EMAAtOffset(series, fastPeriod, offset) - EMAAtOffset(series, slowPeriod, offset);
        }

        var k = 2.0 / (signalPeriod + 1);
        var ema = macdValues[^1];
        for (var i = signalPeriod - 2; i >= 0; i--)
        {
            ema = (macdValues[i] * k) + (ema * (1 - k));
        }

        return ema;
    }

    private static double EMAAtOffset(Func<int, decimal> series, int length, int barsAgo)
    {
        var k = 2.0 / (length + 1);
        var start = barsAgo + length - 1;
        var ema = (double)series(start);
        for (var i = start - 1; i >= barsAgo; i--)
        {
            ema = ((double)series(i) * k) + (ema * (1 - k));
        }

        return ema;
    }

    public static BollingerValue BollingerBands(Func<int, decimal> series, int period, double stdDevMultiplier) =>
        BollingerBandsAt(series, period, stdDevMultiplier, 0);

    public static BollingerValue BollingerBandsAt(
        Func<int, decimal> series,
        int period,
        double stdDevMultiplier,
        int barsAgo)
    {
        var middle = SMA(i => series(barsAgo + i), period);
        var std = StdDevAt(series, period, barsAgo);
        return new BollingerValue(
            middle + (stdDevMultiplier * std),
            middle,
            middle - (stdDevMultiplier * std));
    }

    public static StochasticValue Stochastic(BarSeries data, int kPeriod, int kSmooth, int dPeriod) =>
        StochasticAt(data, kPeriod, kSmooth, dPeriod, 0);

    public static StochasticValue StochasticAt(BarSeries data, int kPeriod, int kSmooth, int dPeriod, int barsAgo)
    {
        if (kPeriod <= 0 || kSmooth <= 0 || dPeriod <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(kPeriod));
        }

        double RawK(int offset)
        {
            var highest = Highest(i => data.High(offset + i), kPeriod);
            var lowest = Lowest(i => data.Low(offset + i), kPeriod);
            var close = (double)data.Close(offset);
            if (highest <= lowest)
            {
                return 50;
            }

            return (close - lowest) / (highest - lowest) * 100d;
        }

        var smoothK = 0d;
        for (var i = 0; i < kSmooth; i++)
        {
            smoothK += RawK(barsAgo + i);
        }

        smoothK /= kSmooth;
        var d = 0d;
        for (var i = 0; i < dPeriod; i++)
        {
            var localK = 0d;
            for (var j = 0; j < kSmooth; j++)
            {
                localK += RawK(barsAgo + i + j);
            }

            localK /= kSmooth;
            d += localK;
        }

        d /= dPeriod;
        return new StochasticValue(smoothK, d);
    }

    public static AdxValue ADX(BarSeries data, int period) => ADXAt(data, period, 0);

    public static AdxValue ADXAt(BarSeries data, int period, int barsAgo)
    {
        if (period <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(period));
        }

        var newest = barsAgo;
        var oldestNeeded = newest + (period * 3);
        if (data.Count <= oldestNeeded)
        {
            return new AdxValue(0, 0, 0);
        }

        static double WilderSum(double previousSum, double current, int p) =>
            previousSum - (previousSum / p) + current;

        static double WilderAverage(double previousAvg, double current, int p) =>
            ((previousAvg * (p - 1)) + current) / p;

        double trSum = 0;
        double plusDmSum = 0;
        double minusDmSum = 0;
        var trSamples = 0;
        var dxSeed = new List<double>(period);
        double adx = 0;
        var adxReady = false;
        double plusDi = 0;
        double minusDi = 0;

        for (var offset = oldestNeeded; offset >= newest; offset--)
        {
            var high = (double)data.High(offset);
            var low = (double)data.Low(offset);
            var prevHigh = (double)data.High(offset + 1);
            var prevLow = (double)data.Low(offset + 1);
            var prevClose = (double)data.Close(offset + 1);
            var up = high - prevHigh;
            var down = prevLow - low;
            var pDm = up > down && up > 0 ? up : 0;
            var mDm = down > up && down > 0 ? down : 0;
            var tr = Math.Max(high - low, Math.Max(Math.Abs(high - prevClose), Math.Abs(low - prevClose)));

            if (trSamples < period)
            {
                trSum += tr;
                plusDmSum += pDm;
                minusDmSum += mDm;
                trSamples++;
                continue;
            }

            trSum = WilderSum(trSum, tr, period);
            plusDmSum = WilderSum(plusDmSum, pDm, period);
            minusDmSum = WilderSum(minusDmSum, mDm, period);

            if (trSum == 0)
            {
                continue;
            }

            plusDi = 100 * plusDmSum / trSum;
            minusDi = 100 * minusDmSum / trSum;
            var diSum = plusDi + minusDi;
            var dx = diSum == 0 ? 0 : 100 * Math.Abs(plusDi - minusDi) / diSum;
            dx = Math.Clamp(dx, 0, 100);

            if (!adxReady)
            {
                dxSeed.Add(dx);
                if (dxSeed.Count < period)
                {
                    continue;
                }

                adx = dxSeed.Average();
                adxReady = true;
            }
            else
            {
                adx = WilderAverage(adx, dx, period);
            }

            adx = Math.Clamp(adx, 0, 100);
        }

        if (!adxReady || trSum == 0)
        {
            return new AdxValue(0, 0, 0);
        }

        plusDi = Math.Clamp(plusDi, 0, 100);
        minusDi = Math.Clamp(minusDi, 0, 100);
        return new AdxValue(adx, plusDi, minusDi);
    }

    public static double VWAP(BarSeries data) => VWAPAt(data, 0);

    public static double VWAPAt(BarSeries data, int barsAgo)
    {
        if (data.Count == 0)
        {
            return 0;
        }

        var sessionDate = TaipeiDate(data.Time(barsAgo));
        double pv = 0;
        double vol = 0;
        for (var i = barsAgo; i >= 0; i--)
        {
            if (!string.Equals(TaipeiDate(data.Time(i)), sessionDate, StringComparison.Ordinal))
            {
                break;
            }

            var typical = ((double)data.High(i) + (double)data.Low(i) + (double)data.Close(i)) / 3d;
            var v = (double)data.Volume(i);
            pv += typical * v;
            vol += v;
        }

        return vol == 0 ? (double)data.Close(barsAgo) : pv / vol;
    }

    private static string TaipeiDate(DateTimeOffset utc) =>
        TimeZoneInfo.ConvertTime(utc, TaipeiTz).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}