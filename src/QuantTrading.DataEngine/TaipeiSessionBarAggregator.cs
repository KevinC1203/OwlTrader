namespace QuantTrading.DataEngine;

using QuantTrading.Domain;

/// <summary>
/// Tick-to-bar aggregation for configurable intervals aligned to TAIFEX Taipei sessions.
/// Emits the forming bar on every trade (<see cref="Bar.IsClosed"/> false) and a closed bar when the period rolls.
/// </summary>
public sealed class TaipeiSessionBarAggregator
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "Taipei Standard Time" : "Asia/Taipei");

    private readonly BarType _barType;
    private readonly int _intervalMinutes;
    private readonly string _sessionMode;
    private readonly string _source;
    private Bar? _forming;

    public TaipeiSessionBarAggregator(BarType barType, int intervalMinutes, string session, string source = "DataEngine")
    {
        if (intervalMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(intervalMinutes));
        }

        _barType = barType;
        _intervalMinutes = intervalMinutes;
        _sessionMode = string.IsNullOrWhiteSpace(session) ? "regular" : session.Trim().ToLowerInvariant();
        _source = source;
    }

    public IReadOnlyList<Bar> OnTrade(TradeTick trade)
    {
        ArgumentNullException.ThrowIfNull(trade);
        if (trade.IsTrial)
        {
            return Array.Empty<Bar>();
        }

        if (!TryResolveBucket(trade.EventTimestamp.Value, out var bucketStartNs, out var bucketEndNs))
        {
            if (_forming is not null)
            {
                var closed = _forming with { IsClosed = true };
                _forming = null;
                return [closed];
            }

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

    private bool TryResolveBucket(long eventNs, out long bucketStartNs, out long bucketEndNs)
    {
        bucketStartNs = 0;
        bucketEndNs = 0;
        var utc = DateTimeOffset.FromUnixTimeMilliseconds(eventNs / 1_000_000L).UtcDateTime;
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, Taipei);
        var minutesOfDay = local.Hour * 60 + local.Minute;
        if (!MatchesSession(minutesOfDay))
        {
            return false;
        }

        if (_intervalMinutes >= 24 * 60)
        {
            var dayStart = new DateTime(local.Year, local.Month, local.Day, 0, 0, 0, DateTimeKind.Unspecified);
            var dayStartUtc = TimeZoneInfo.ConvertTimeToUtc(dayStart, Taipei);
            bucketStartNs = new DateTimeOffset(dayStartUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
            bucketEndNs = bucketStartNs + (long)TimeSpan.FromDays(1).TotalMilliseconds * 1_000_000L;
            return true;
        }

        if (!TryGetSessionAnchor(minutesOfDay, out var anchorMinutes, out var sessionEndMinutes))
        {
            return false;
        }

        var offsetFromAnchor = minutesOfDay - anchorMinutes;
        if (offsetFromAnchor < 0)
        {
            return false;
        }

        var bucketIndex = offsetFromAnchor / _intervalMinutes;
        var bucketStartMinutes = anchorMinutes + bucketIndex * _intervalMinutes;
        var bucketEndMinutes = Math.Min(bucketStartMinutes + _intervalMinutes, sessionEndMinutes);
        var bucketStartLocal = new DateTime(
            local.Year,
            local.Month,
            local.Day,
            bucketStartMinutes / 60,
            bucketStartMinutes % 60,
            0,
            DateTimeKind.Unspecified);
        if (bucketStartMinutes >= 24 * 60)
        {
            bucketStartLocal = bucketStartLocal.AddDays(1);
        }

        var bucketStartUtc = TimeZoneInfo.ConvertTimeToUtc(bucketStartLocal, Taipei);
        bucketStartNs = new DateTimeOffset(bucketStartUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        var bucketEndUtc = bucketStartUtc.AddMinutes(_intervalMinutes);
        bucketEndNs = new DateTimeOffset(bucketEndUtc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L;
        return true;
    }

    private bool MatchesSession(int minutesOfDay)
    {
        var isDay = minutesOfDay is >= 8 * 60 + 45 and < 13 * 60 + 45;
        var isNight = minutesOfDay is >= 15 * 60 or < 5 * 60;
        return _sessionMode switch
        {
            "all" or "both" => isDay || isNight,
            "regular" => isDay,
            "afterhours" or "after_hours" => isNight,
            _ => true,
        };
    }

    private bool TryGetSessionAnchor(int minutesOfDay, out int anchorMinutes, out int sessionEndMinutes)
    {
        anchorMinutes = 0;
        sessionEndMinutes = 0;
        var isDay = minutesOfDay is >= 8 * 60 + 45 and < 13 * 60 + 45;
        var isNight = minutesOfDay is >= 15 * 60 or < 5 * 60;
        if (_sessionMode is "regular" or "day" && isDay)
        {
            anchorMinutes = 8 * 60 + 45;
            sessionEndMinutes = 13 * 60 + 45;
            return true;
        }

        if (_sessionMode is "afterhours" or "after_hours" && isNight)
        {
            anchorMinutes = minutesOfDay < 5 * 60 ? -9 * 60 : 15 * 60;
            sessionEndMinutes = 5 * 60;
            if (minutesOfDay >= 15 * 60)
            {
                anchorMinutes = 15 * 60;
                sessionEndMinutes = 24 * 60 + 5 * 60;
            }

            return true;
        }

        if (_sessionMode is "all" or "both")
        {
            if (isDay)
            {
                anchorMinutes = 8 * 60 + 45;
                sessionEndMinutes = 13 * 60 + 45;
                return true;
            }

            if (isNight)
            {
                anchorMinutes = minutesOfDay >= 15 * 60 ? 15 * 60 : -9 * 60;
                sessionEndMinutes = minutesOfDay >= 15 * 60 ? 24 * 60 + 5 * 60 : 5 * 60;
                return true;
            }
        }

        return false;
    }
}