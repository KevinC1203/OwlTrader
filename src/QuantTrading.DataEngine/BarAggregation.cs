namespace QuantTrading.DataEngine;

using QuantTrading.Domain;

public static class BarAggregation
{
    public const long NanosecondsPerMinute = 60_000_000_000L;

    public static readonly BarType OneMinute = new("1m");

    public static readonly BarType OneDay = new("1d");

    public static long FloorToMinute(long utcNanoseconds) =>
        utcNanoseconds / NanosecondsPerMinute * NanosecondsPerMinute;

    public static bool TryParseInterval(string interval, out BarType barType, out int minutes)
    {
        var normalized = interval.Trim().ToLowerInvariant();
        minutes = normalized switch
        {
            "1m" => 1,
            "5m" => 5,
            "15m" => 15,
            "30m" => 30,
            "60m" or "1h" => 60,
            "1d" => 24 * 60,
            _ => 0,
        };
        if (minutes <= 0)
        {
            barType = OneMinute;
            return false;
        }

        barType = minutes >= 24 * 60 ? OneDay : new BarType(normalized);
        return true;
    }
}

public sealed class OneMinuteBarAggregator
{
    private Bar? _forming;

    public IReadOnlyList<Bar> OnTrade(TradeTick trade, string source = "DataEngine")
    {
        ArgumentNullException.ThrowIfNull(trade);
        if (trade.IsTrial)
        {
            return Array.Empty<Bar>();
        }

        var events = new List<Bar>();
        var minuteStart = BarAggregation.FloorToMinute(trade.EventTimestamp.Value);
        var minuteEnd = minuteStart + BarAggregation.NanosecondsPerMinute;

        if (_forming is null || _forming.StartTimestamp.Value != minuteStart)
        {
            if (_forming is not null)
            {
                events.Add(_forming with { IsClosed = true });
            }

            _forming = new Bar
            {
                InstrumentId = trade.InstrumentId,
                BarType = BarAggregation.OneMinute,
                Open = trade.Price,
                High = trade.Price,
                Low = trade.Price,
                Close = trade.Price,
                Volume = trade.Quantity,
                StartTimestamp = new UtcNanoseconds(minuteStart),
                EndTimestamp = new UtcNanoseconds(minuteEnd),
                IsClosed = false,
                Source = source,
            };
        }
        else
        {
            _forming = _forming with
            {
                High = new Price(Math.Max(_forming.High.Value, trade.Price.Value)),
                Low = new Price(Math.Min(_forming.Low.Value, trade.Price.Value)),
                Close = trade.Price,
                Volume = new Quantity(_forming.Volume.Value + trade.Quantity.Value),
            };
        }

        events.Add(_forming);
        return events;
    }

    public Bar? FlushForming()
    {
        if (_forming is null)
        {
            return null;
        }

        var closed = _forming with { IsClosed = true };
        _forming = null;
        return closed;
    }
}