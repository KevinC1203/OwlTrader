namespace QuantTrading.TradingCalendar;

using QuantTrading.Domain;

public sealed class SymbolContinuousContractResolver
{
    private readonly TaifexHolidayCalendar _holidays;
    private readonly TaifexContractRollover? _taifexRollover;
    private readonly IReadOnlyDictionary<string, string> _marketDataPrefixByRoot;

    public SymbolContinuousContractResolver(
        TaifexHolidayCalendar holidays,
        TaifexContractRollover? taifexRollover = null,
        IReadOnlyDictionary<string, string>? marketDataPrefixByRoot = null)
    {
        _holidays = holidays;
        _taifexRollover = taifexRollover;
        _marketDataPrefixByRoot = marketDataPrefixByRoot ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public ActiveContractResolution ResolveActiveContract(SymbolDefinition symbol, DateTimeOffset asOfUtc)
    {
        if (!symbol.IsContinuous || symbol.ContinuousConfig is null)
        {
            throw new InvalidOperationException($"Symbol {symbol.Symbol} is not a continuous futures definition.");
        }

        var config = symbol.ContinuousConfig;
        var tz = TimeZoneInfo.FindSystemTimeZoneById(
            string.IsNullOrWhiteSpace(symbol.SessionTimeZone) || symbol.SessionTimeZone == "Exchange"
                ? "Asia/Taipei"
                : symbol.SessionTimeZone);
        var asOfLocal = TimeZoneInfo.ConvertTime(asOfUtc, tz);
        var tradingDay = CustomSessionFilter.GetTradingDate(asOfUtc, symbol.Sessions, symbol.SessionTimeZone, _holidays);
        var contracts = BuildContractSchedule(config);
        if (contracts.Count == 0)
        {
            throw new InvalidOperationException($"No contract months configured for {symbol.Symbol}.");
        }

        return PickActiveContract(symbol.Symbol, contracts, config, asOfLocal);
    }

    public IReadOnlyList<RolloverScheduleEntry> GetUpcomingRollovers(
        SymbolDefinition symbol,
        DateOnly fromTradingDay,
        int count)
    {
        if (!symbol.IsContinuous || symbol.ContinuousConfig is null)
        {
            return [];
        }

        var config = symbol.ContinuousConfig;
        var contracts = BuildContractSchedule(config);
        var entries = new List<RolloverScheduleEntry>();
        foreach (var pair in contracts.Zip(contracts.Skip(1)))
        {
            var from = pair.First;
            var to = pair.Second;
            var rolloverDay = from.RolloverTradingDay;
            if (rolloverDay < fromTradingDay)
            {
                continue;
            }

            entries.Add(new RolloverScheduleEntry
            {
                RolloverTradingDay = rolloverDay,
                RolloverTime = config.RolloverTime,
                FromExpiryYyyyMm = from.ExpiryYyyyMm,
                ToExpiryYyyyMm = to.ExpiryYyyyMm,
                ToCanonicalContractId = FormatCanonical(config.RootSymbol, to.ExpiryYyyyMm),
                ToBrokerMarketDataSymbol = TryFormatBroker(config, to.ExpiryYyyyMm),
            });
            if (entries.Count >= count)
            {
                break;
            }
        }

        return entries;
    }

    private ActiveContractResolution PickActiveContract(
        string continuousSymbol,
        IReadOnlyList<ContractScheduleRow> contracts,
        ContinuousFuturesConfig config,
        DateTimeOffset asOfLocal)
    {
        for (var i = 0; i < contracts.Count; i++)
        {
            var row = contracts[i];
            var rolloverInstant = row.RolloverTradingDay.ToDateTime(config.RolloverTime);
            var rolloverOffset = new DateTimeOffset(rolloverInstant, asOfLocal.Offset);
            if (asOfLocal < rolloverOffset)
            {
                var next = i + 1 < contracts.Count ? contracts[i + 1] : null;
                return new ActiveContractResolution
                {
                    ContinuousSymbol = continuousSymbol,
                    RootSymbol = config.RootSymbol,
                    CanonicalContractId = FormatCanonical(config.RootSymbol, row.ExpiryYyyyMm),
                    BrokerMarketDataSymbol = TryFormatBroker(config, row.ExpiryYyyyMm),
                    ExpiryYyyyMm = row.ExpiryYyyyMm,
                    LastTradingDay = row.LastTradingDay,
                    RolloverTradingDay = row.RolloverTradingDay,
                    RolloverTime = config.RolloverTime,
                    NextExpiryYyyyMm = next?.ExpiryYyyyMm,
                    EffectiveFrom = rolloverOffset,
                };
            }
        }

        var last = contracts[^1];
        return new ActiveContractResolution
        {
            ContinuousSymbol = continuousSymbol,
            RootSymbol = config.RootSymbol,
            CanonicalContractId = FormatCanonical(config.RootSymbol, last.ExpiryYyyyMm),
            BrokerMarketDataSymbol = TryFormatBroker(config, last.ExpiryYyyyMm),
            ExpiryYyyyMm = last.ExpiryYyyyMm,
            LastTradingDay = last.LastTradingDay,
            RolloverTradingDay = last.RolloverTradingDay,
            RolloverTime = config.RolloverTime,
            NextExpiryYyyyMm = null,
            EffectiveFrom = DateTimeOffset.MinValue,
        };
    }

    private List<ContractScheduleRow> BuildContractSchedule(ContinuousFuturesConfig config)
    {
        var months = config.ContractMonths.OrderBy(m => m).ToList();
        var years = Enumerable.Range(DateTime.UtcNow.Year - 1, 6).ToList();
        var rows = new List<ContractScheduleRow>();
        foreach (var year in years)
        {
            foreach (var month in months)
            {
                var expiryYyyyMm = $"{year:D4}{month:D2}";
                var lastDay = ResolveLastTradingDay(config, year, month, expiryYyyyMm);
                var rolloverDay = ResolveRolloverTradingDay(config, lastDay);
                rows.Add(new ContractScheduleRow(expiryYyyyMm, lastDay, rolloverDay));
            }
        }

        rows = rows.OrderBy(r => r.ExpiryYyyyMm, StringComparer.Ordinal).ToList();
        return rows;
    }

    private DateOnly ResolveLastTradingDay(ContinuousFuturesConfig config, int year, int month, string expiryYyyyMm)
    {
        if (_taifexRollover is not null)
        {
            try
            {
                return _taifexRollover.GetLastTradingDay(config.RootSymbol, expiryYyyyMm);
            }
            catch (InvalidOperationException)
            {
            }
        }

        return config.RolloverRuleType switch
        {
            CustomRolloverRuleKind.NthWeekdayOfMonth when config.NthWeekday is { } nth =>
                GetNthWeekdayOfMonth(year, month, nth.Weekday, nth.Nth),
            CustomRolloverRuleKind.FixedDayOfMonth when config.FixedDayOfMonth is { } fixedDay =>
                AdjustToTradingDay(new DateOnly(year, month, Math.Min(fixedDay.DayOfMonth, DateTime.DaysInMonth(year, month))),
                    fixedDay.TradingDayOffset),
            _ => GetNthWeekdayOfMonth(year, month, DayOfWeek.Wednesday, 3),
        };
    }

    private DateOnly ResolveRolloverTradingDay(ContinuousFuturesConfig config, DateOnly lastTradingDay)
    {
        return config.RolloverRuleType switch
        {
            CustomRolloverRuleKind.DaysBeforeExpiry when config.DaysBeforeExpiry is { } rule =>
                rule.UseCalendarDays
                    ? lastTradingDay.AddDays(-rule.TradingDaysBeforeExpiry)
                    : _holidays.AddTradingDays(lastTradingDay, -rule.TradingDaysBeforeExpiry),
            CustomRolloverRuleKind.NthWeekdayOfMonth when config.NthWeekday is { } nth =>
                ApplyRolloverAnchor(
                    GetNthWeekdayOfMonth(lastTradingDay.Year, lastTradingDay.Month, nth.Weekday, nth.Nth),
                    nth.TradingDayOffset),
            CustomRolloverRuleKind.FixedDayOfMonth when config.FixedDayOfMonth is { } fixedDay =>
                ApplyRolloverAnchor(
                    new DateOnly(
                        lastTradingDay.Year,
                        lastTradingDay.Month,
                        Math.Min(fixedDay.DayOfMonth, DateTime.DaysInMonth(lastTradingDay.Year, lastTradingDay.Month))),
                    fixedDay.TradingDayOffset),
            _ when _taifexRollover is not null =>
                _taifexRollover.GetRollTriggerDay(config.RootSymbol, FormatExpiryFromLastDay(lastTradingDay)),
            _ => _holidays.AddTradingDays(lastTradingDay, -2),
        };
    }

    private static string FormatExpiryFromLastDay(DateOnly lastTradingDay) =>
        $"{lastTradingDay.Year:D4}{lastTradingDay.Month:D2}";

    private DateOnly ApplyRolloverAnchor(DateOnly calendarAnchor, int tradingDayOffset)
    {
        if (tradingDayOffset < 0)
        {
            return _holidays.AddTradingDays(calendarAnchor, tradingDayOffset);
        }

        var shifted = _holidays.IsTradingDay(calendarAnchor)
            ? calendarAnchor
            : _holidays.GetNextTradingDay(calendarAnchor.AddDays(-1));
        return tradingDayOffset == 0
            ? shifted
            : _holidays.AddTradingDays(shifted, tradingDayOffset);
    }

    private DateOnly AdjustToTradingDay(DateOnly anchor, int tradingDayOffset) =>
        ApplyRolloverAnchor(anchor, tradingDayOffset);

    private static DateOnly GetNthWeekdayOfMonth(int year, int month, DayOfWeek weekday, int nth)
    {
        if (nth <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(nth));
        }

        var date = new DateOnly(year, month, 1);
        var found = 0;
        while (date.Month == month)
        {
            if (date.DayOfWeek == weekday)
            {
                found++;
                if (found == nth)
                {
                    return date;
                }
            }

            date = date.AddDays(1);
        }

        throw new InvalidOperationException($"Month {year}-{month:D2} has no {nth}th {weekday}.");
    }

    private string? TryFormatBroker(ContinuousFuturesConfig config, string expiryYyyyMm)
    {
        var prefix = config.ContractCodePrefix;
        if (string.IsNullOrWhiteSpace(prefix)
            && _marketDataPrefixByRoot.TryGetValue(config.RootSymbol, out var mapped))
        {
            prefix = mapped;
        }

        return string.IsNullOrWhiteSpace(prefix)
            ? null
            : TaifexBrokerContractCodec.FormatMarketDataSymbol(prefix, expiryYyyyMm);
    }

    private static string FormatCanonical(string rootSymbol, string expiryYyyyMm) => $"{rootSymbol}{expiryYyyyMm}";

    private sealed record ContractScheduleRow(string ExpiryYyyyMm, DateOnly LastTradingDay, DateOnly RolloverTradingDay);
}