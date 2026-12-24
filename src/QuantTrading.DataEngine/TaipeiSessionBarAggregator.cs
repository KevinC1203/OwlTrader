namespace QuantTrading.DataEngine;

using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class TaipeiSessionBarAggregator
{
    private readonly BarType _barType;
    private readonly int _intervalMinutes;
    private readonly string _sessionMode;
    private readonly string _source;
    private readonly TaifexHolidayCalendar? _holidaysForDaily;
    private Bar? _forming;

    public TaipeiSessionBarAggregator(
        BarType barType,
        int intervalMinutes,
        string session,
        string source = "DataEngine",
        TaifexHolidayCalendar? holidaysForDaily = null)
    {
        if (intervalMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(intervalMinutes));
        }

        _barType = barType;
        _intervalMinutes = intervalMinutes;
        _sessionMode = string.IsNullOrWhiteSpace(session) ? "regular" : session.Trim().ToLowerInvariant();
        _source = source;
        _holidaysForDaily = intervalMinutes >= 24 * 60 ? holidaysForDaily : null;
        if (intervalMinutes >= 24 * 60 && _holidaysForDaily is null)
        {
            throw new ArgumentException("Daily aggregation requires a TAIFEX holiday calendar.", nameof(holidaysForDaily));
        }
    }

    public IReadOnlyList<Bar> OnTrade(TradeTick trade)
    {
        ArgumentNullException.ThrowIfNull(trade);
        if (trade.IsTrial)
        {
            return Array.Empty<Bar>();
        }

        if (!TaipeiBarBucketMath.TryResolveBucketStartNs(
                trade.EventTimestamp.Value,
                _intervalMinutes,
                _sessionMode,
                _holidaysForDaily,
                out var bucketStartNs,
                out var bucketEndNs))
        {
            return FlushFormingIfAny();
        }

        if (_forming is not null && bucketStartNs < _forming.StartTimestamp.Value)
        {
            return Array.Empty<Bar>();
        }

        var events = new List<Bar>();
        if (_forming is null || _forming.StartTimestamp.Value != bucketStartNs)
        {
            if (_forming is not null)
            {
                events.Add(_forming with { IsClosed = true });
            }

            _forming = new Bar
            {
                InstrumentId = trade.InstrumentId,
                BarType = _barType,
                Open = trade.Price,
                High = trade.Price,
                Low = trade.Price,
                Close = trade.Price,
                Volume = trade.Quantity,
                StartTimestamp = new UtcNanoseconds(bucketStartNs),
                EndTimestamp = new UtcNanoseconds(bucketEndNs),
                IsClosed = false,
                Source = _source,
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

    public IReadOnlyList<Bar> FlushIfSessionEnded(long eventNs)
    {
        if (_forming is null)
        {
            return Array.Empty<Bar>();
        }

        if (_intervalMinutes >= 24 * 60)
        {
            return FlushDailyIfTradingDayEnded(eventNs);
        }

        var local = TaifexExchangeTradingDay.ToTaipei(new UtcNanoseconds(eventNs));
        var minutesOfDay = local.Hour * 60 + local.Minute;
        if (TaipeiBarBucketMath.MatchesSession(minutesOfDay, _sessionMode))
        {
            return Array.Empty<Bar>();
        }

        return FlushFormingIfAny();
    }

    private IReadOnlyList<Bar> FlushDailyIfTradingDayEnded(long eventNs)
    {
        if (_holidaysForDaily is null)
        {
            return Array.Empty<Bar>();
        }

        var local = TaifexExchangeTradingDay.ToTaipei(new UtcNanoseconds(eventNs));
        var minutesOfDay = local.Hour * 60 + local.Minute;
        var formingTradingDay = TaifexExchangeTradingDay.FromUtcNanoseconds(
            _forming!.StartTimestamp,
            _holidaysForDaily);
        var eventTradingDay = TaifexExchangeTradingDay.FromTaipeiLocal(local, _holidaysForDaily);
        if (eventTradingDay > formingTradingDay)
        {
            return FlushFormingIfAny();
        }

        if (eventTradingDay == formingTradingDay && minutesOfDay >= 13 * 60 + 45)
        {
            return FlushFormingIfAny();
        }

        return Array.Empty<Bar>();
    }

    public Bar? FlushForming()
    {
        var closed = FlushFormingIfAny();
        return closed.Count > 0 ? closed[0] : null;
    }

    private IReadOnlyList<Bar> FlushFormingIfAny()
    {
        if (_forming is null)
        {
            return Array.Empty<Bar>();
        }

        var closed = _forming with { IsClosed = true };
        _forming = null;
        return [closed];
    }
}