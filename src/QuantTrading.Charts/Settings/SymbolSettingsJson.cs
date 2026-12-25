namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using System.Text.Json.Serialization;
using QuantTrading.Domain;

public static class SymbolSettingsJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public sealed class FileRoot
    {
        public string? Version { get; init; }

        public List<SymbolDto>? Symbols { get; init; }
    }

    public sealed class SymbolDto
    {
        public string? Symbol { get; init; }

        public string? DisplayName { get; init; }

        public string? Description { get; init; }

        public string? AssetClass { get; init; }

        public string? Exchange { get; init; }

        public int PriceScaleDenominator { get; init; } = 1;

        public int MinMovement { get; init; } = 1;

        public decimal BigPointValue { get; init; }

        public string? Currency { get; init; }

        public string? SessionTimeZone { get; init; }

        public List<SessionDto>? Sessions { get; init; }

        public bool IsContinuous { get; init; }

        public ContinuousDto? ContinuousConfig { get; init; }
    }

    public sealed class SessionDto
    {
        public string? OpenDay { get; init; }

        public string? OpenTime { get; init; }

        public string? CloseDay { get; init; }

        public string? CloseTime { get; init; }

        public bool SessionEnd { get; init; }

        public string? Label { get; init; }
    }

    public sealed class ContinuousDto
    {
        public string? RootSymbol { get; init; }

        public List<int>? ContractMonths { get; init; }

        public string? ContractCodePrefix { get; init; }

        public string? RolloverRuleType { get; init; }

        public NthWeekdayDto? NthWeekday { get; init; }

        public DaysBeforeExpiryDto? DaysBeforeExpiry { get; init; }

        public FixedDayDto? FixedDayOfMonth { get; init; }

        public string? RolloverTime { get; init; }

        public string? BackAdjustmentMode { get; init; }
    }

    public sealed class NthWeekdayDto
    {
        public int Nth { get; init; }

        public string? Weekday { get; init; }

        public int TradingDayOffset { get; init; }
    }

    public sealed class DaysBeforeExpiryDto
    {
        public int TradingDaysBeforeExpiry { get; init; }

        public bool UseCalendarDays { get; init; }
    }

    public sealed class FixedDayDto
    {
        public int DayOfMonth { get; init; }

        public int TradingDayOffset { get; init; }
    }

    public static SymbolDefinition ToDomain(SymbolDto dto, bool builtIn)
    {
        if (string.IsNullOrWhiteSpace(dto.Symbol))
        {
            throw new InvalidDataException("Symbol is required.");
        }

        if (string.IsNullOrWhiteSpace(dto.Exchange))
        {
            throw new InvalidDataException($"Exchange is required for {dto.Symbol}.");
        }

        return new SymbolDefinition
        {
            Symbol = dto.Symbol.Trim().ToUpperInvariant(),
            DisplayName = dto.DisplayName,
            Description = dto.Description,
            AssetClass = ParseAssetClass(dto.AssetClass),
            Exchange = dto.Exchange.Trim().ToUpperInvariant(),
            PriceScaleDenominator = dto.PriceScaleDenominator <= 0 ? 1 : dto.PriceScaleDenominator,
            MinMovement = dto.MinMovement <= 0 ? 1 : dto.MinMovement,
            BigPointValue = dto.BigPointValue,
            Currency = string.IsNullOrWhiteSpace(dto.Currency) ? "TWD" : dto.Currency.Trim().ToUpperInvariant(),
            SessionTimeZone = string.IsNullOrWhiteSpace(dto.SessionTimeZone) ? "Asia/Taipei" : dto.SessionTimeZone.Trim(),
            Sessions = (dto.Sessions ?? []).Select(ToSession).ToList(),
            IsContinuous = dto.IsContinuous,
            ContinuousConfig = dto.IsContinuous ? ToContinuous(dto.ContinuousConfig, dto.Symbol) : null,
            IsBuiltIn = builtIn,
        };
    }

    public static SymbolDto FromDomain(SymbolDefinition symbol) => new()
    {
        Symbol = symbol.Symbol,
        DisplayName = symbol.DisplayName,
        Description = symbol.Description,
        AssetClass = symbol.AssetClass.ToString(),
        Exchange = symbol.Exchange,
        PriceScaleDenominator = symbol.PriceScaleDenominator,
        MinMovement = symbol.MinMovement,
        BigPointValue = symbol.BigPointValue,
        Currency = symbol.Currency,
        SessionTimeZone = symbol.SessionTimeZone,
        Sessions = symbol.Sessions.Select(FromSession).ToList(),
        IsContinuous = symbol.IsContinuous,
        ContinuousConfig = symbol.ContinuousConfig is null ? null : FromContinuous(symbol.ContinuousConfig),
    };

    private static TradingSessionRule ToSession(SessionDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.OpenDay) || string.IsNullOrWhiteSpace(dto.CloseDay))
        {
            throw new InvalidDataException("Session open/close day is required.");
        }

        return new TradingSessionRule
        {
            OpenDay = Enum.Parse<DayOfWeek>(dto.OpenDay, ignoreCase: true),
            OpenTime = TimeOnly.Parse(dto.OpenTime ?? "00:00"),
            CloseDay = Enum.Parse<DayOfWeek>(dto.CloseDay, ignoreCase: true),
            CloseTime = TimeOnly.Parse(dto.CloseTime ?? "00:00"),
            SessionEnd = dto.SessionEnd,
            Label = dto.Label,
        };
    }

    public static SessionDto FromSession(TradingSessionRule rule) => new()
    {
        OpenDay = rule.OpenDay.ToString(),
        OpenTime = rule.OpenTime.ToString("HH:mm"),
        CloseDay = rule.CloseDay.ToString(),
        CloseTime = rule.CloseTime.ToString("HH:mm"),
        SessionEnd = rule.SessionEnd,
        Label = rule.Label,
    };

    private static ContinuousFuturesConfig ToContinuous(ContinuousDto? dto, string symbol)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.RootSymbol))
        {
            throw new InvalidDataException($"Continuous config is required for {symbol}.");
        }

        var months = dto.ContractMonths is { Count: > 0 }
            ? dto.ContractMonths
            : Enumerable.Range(1, 12).ToList();
        return new ContinuousFuturesConfig
        {
            RootSymbol = dto.RootSymbol.Trim().ToUpperInvariant(),
            ContractMonths = months,
            ContractCodePrefix = dto.ContractCodePrefix,
            RolloverRuleType = ParseRolloverKind(dto.RolloverRuleType),
            NthWeekday = dto.NthWeekday is null
                ? null
                : new NthWeekdayRolloverRule
                {
                    Nth = dto.NthWeekday.Nth,
                    Weekday = Enum.Parse<DayOfWeek>(dto.NthWeekday.Weekday ?? "Wednesday", ignoreCase: true),
                    TradingDayOffset = dto.NthWeekday.TradingDayOffset,
                },
            DaysBeforeExpiry = dto.DaysBeforeExpiry is null
                ? null
                : new DaysBeforeExpiryRolloverRule
                {
                    TradingDaysBeforeExpiry = dto.DaysBeforeExpiry.TradingDaysBeforeExpiry,
                    UseCalendarDays = dto.DaysBeforeExpiry.UseCalendarDays,
                },
            FixedDayOfMonth = dto.FixedDayOfMonth is null
                ? null
                : new FixedDayOfMonthRolloverRule
                {
                    DayOfMonth = dto.FixedDayOfMonth.DayOfMonth,
                    TradingDayOffset = dto.FixedDayOfMonth.TradingDayOffset,
                },
            RolloverTime = TimeOnly.Parse(dto.RolloverTime ?? "13:30"),
            BackAdjustmentMode = ParseBackAdjustment(dto.BackAdjustmentMode),
        };
    }

    public static ContinuousDto FromContinuous(ContinuousFuturesConfig config) => new()
    {
        RootSymbol = config.RootSymbol,
        ContractMonths = config.ContractMonths.ToList(),
        ContractCodePrefix = config.ContractCodePrefix,
        RolloverRuleType = config.RolloverRuleType.ToString(),
        NthWeekday = config.NthWeekday is null
            ? null
            : new NthWeekdayDto
            {
                Nth = config.NthWeekday.Nth,
                Weekday = config.NthWeekday.Weekday.ToString(),
                TradingDayOffset = config.NthWeekday.TradingDayOffset,
            },
        DaysBeforeExpiry = config.DaysBeforeExpiry is null
            ? null
            : new DaysBeforeExpiryDto
            {
                TradingDaysBeforeExpiry = config.DaysBeforeExpiry.TradingDaysBeforeExpiry,
                UseCalendarDays = config.DaysBeforeExpiry.UseCalendarDays,
            },
        FixedDayOfMonth = config.FixedDayOfMonth is null
            ? null
            : new FixedDayDto
            {
                DayOfMonth = config.FixedDayOfMonth.DayOfMonth,
                TradingDayOffset = config.FixedDayOfMonth.TradingDayOffset,
            },
        RolloverTime = config.RolloverTime.ToString("HH:mm"),
        BackAdjustmentMode = config.BackAdjustmentMode.ToString(),
    };

    private static SymbolAssetClass ParseAssetClass(string? raw) =>
        Enum.TryParse<SymbolAssetClass>(raw, ignoreCase: true, out var value)
            ? value
            : SymbolAssetClass.Futures;

    private static CustomRolloverRuleKind ParseRolloverKind(string? raw) =>
        Enum.TryParse<CustomRolloverRuleKind>(raw, ignoreCase: true, out var value)
            ? value
            : CustomRolloverRuleKind.DaysBeforeExpiry;

    private static ContinuousBackAdjustmentMode ParseBackAdjustment(string? raw) =>
        Enum.TryParse<ContinuousBackAdjustmentMode>(raw, ignoreCase: true, out var value)
            ? value
            : ContinuousBackAdjustmentMode.None;
}