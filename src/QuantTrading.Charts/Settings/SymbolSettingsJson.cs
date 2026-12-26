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

        public List<SourceMappingEntryDto>? SourceMappings { get; init; }
    }

    public sealed class SourceMappingEntryDto
    {
        public string? Symbol { get; init; }

        public SourceMappingDto? Mapping { get; init; }
    }

    public sealed class SourceMappingDto
    {
        public List<ExternalCodeDto>? ExternalCodes { get; init; }

        public List<DataSourceDto>? DataSources { get; init; }

        public List<ExecutionMappingDto>? ExecutionMappings { get; init; }

        public string? MergeMode { get; init; }
    }

    public sealed class ExternalCodeDto
    {
        public string? SourceId { get; init; }

        public string? Code { get; init; }

        public string? Note { get; init; }
    }

    public sealed class DataSourceDto
    {
        public int Priority { get; init; }

        public string? SourceType { get; init; }

        public string? SymbolCode { get; init; }

        public bool Enabled { get; init; } = true;
    }

    public sealed class ExecutionMappingDto
    {
        public string? AdapterId { get; init; }

        public string? SymbolCode { get; init; }

        public string? Exchange { get; init; }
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

        public string? StorageSourceId { get; init; }

        public string? SymbolRoot { get; init; }

        public string? ExecutionSymbol { get; init; }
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

        public int ContractRankNearest { get; init; } = 1;

        public string? RolloverMode { get; init; }

        public List<string>? ContractMonthLetters { get; init; }

        public string? MonthCodeScheme { get; init; }

        public int TradingDaysPriorToExpiration { get; init; }

        public int OffsetMonthsPrior { get; init; }

        public int DaysOfHigher { get; init; } = 1;

        public string? EventMetric { get; init; }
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
            StorageSourceId = string.IsNullOrWhiteSpace(dto.StorageSourceId)
                ? null
                : dto.StorageSourceId.Trim().ToLowerInvariant(),
            SymbolRoot = string.IsNullOrWhiteSpace(dto.SymbolRoot) ? null : dto.SymbolRoot.Trim().ToUpperInvariant(),
            ExecutionSymbol = string.IsNullOrWhiteSpace(dto.ExecutionSymbol)
                ? null
                : dto.ExecutionSymbol.Trim().ToUpperInvariant(),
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
        StorageSourceId = symbol.StorageSourceId,
        SymbolRoot = symbol.SymbolRoot,
        ExecutionSymbol = symbol.ExecutionSymbol,
    };

    public static TradingSessionRule ToSession(SessionDto dto)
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
            ContractRankNearest = dto.ContractRankNearest <= 0 ? 1 : dto.ContractRankNearest,
            RolloverMode = ParseCustomFuturesRolloverMode(dto.RolloverMode),
            ContractMonthLetters = (dto.ContractMonthLetters ?? []).Select(l => l.Trim().ToUpperInvariant()).ToList(),
            MonthCodeScheme = ParseMonthCodeScheme(dto.MonthCodeScheme),
            TradingDaysPriorToExpiration = dto.TradingDaysPriorToExpiration,
            OffsetMonthsPrior = dto.OffsetMonthsPrior,
            DaysOfHigher = dto.DaysOfHigher <= 0 ? 1 : dto.DaysOfHigher,
            EventMetric = ParseEventMetric(dto.EventMetric),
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
        BackAdjustmentMode = FormatBackAdjustment(config.BackAdjustmentMode),
        ContractRankNearest = config.ContractRankNearest,
        RolloverMode = config.RolloverMode.ToString(),
        ContractMonthLetters = config.ContractMonthLetters.ToList(),
        MonthCodeScheme = config.MonthCodeScheme.ToString(),
        TradingDaysPriorToExpiration = config.TradingDaysPriorToExpiration,
        OffsetMonthsPrior = config.OffsetMonthsPrior,
        DaysOfHigher = config.DaysOfHigher,
        EventMetric = config.EventMetric.ToString(),
    };

    private static SymbolAssetClass ParseAssetClass(string? raw) =>
        Enum.TryParse<SymbolAssetClass>(raw, ignoreCase: true, out var value)
            ? value
            : SymbolAssetClass.Futures;

    private static CustomRolloverRuleKind ParseRolloverKind(string? raw) =>
        Enum.TryParse<CustomRolloverRuleKind>(raw, ignoreCase: true, out var value)
            ? value
            : CustomRolloverRuleKind.DaysBeforeExpiry;

    private static ContinuousBackAdjustmentMode ParseBackAdjustment(string? raw)
    {
        if (string.Equals(raw, "AbsoluteDifference", StringComparison.OrdinalIgnoreCase))
        {
            return ContinuousBackAdjustmentMode.Difference;
        }

        return Enum.TryParse<ContinuousBackAdjustmentMode>(raw, ignoreCase: true, out var value)
            ? value
            : ContinuousBackAdjustmentMode.None;
    }

    private static string FormatBackAdjustment(ContinuousBackAdjustmentMode mode) =>
        mode switch
        {
            ContinuousBackAdjustmentMode.Difference => "AbsoluteDifference",
            _ => mode.ToString(),
        };

    private static FuturesMonthCodeScheme ParseMonthCodeScheme(string? raw) =>
        Enum.TryParse<FuturesMonthCodeScheme>(raw, ignoreCase: true, out var scheme)
            ? scheme
            : FuturesMonthCodeScheme.Auto;

    private static CustomFuturesRolloverMode ParseCustomFuturesRolloverMode(string? raw) =>
        Enum.TryParse<CustomFuturesRolloverMode>(raw, ignoreCase: true, out var value)
            ? value
            : CustomFuturesRolloverMode.Legacy;

    private static CustomFuturesEventMetric ParseEventMetric(string? raw) =>
        Enum.TryParse<CustomFuturesEventMetric>(raw, ignoreCase: true, out var value)
            ? value
            : CustomFuturesEventMetric.Volume;

    public static SymbolSourceMapping ToSourceMapping(SourceMappingDto? dto)
    {
        if (dto is null)
        {
            return new SymbolSourceMapping();
        }

        return new SymbolSourceMapping
        {
            ExternalCodes = (dto.ExternalCodes ?? [])
                .Where(e => !string.IsNullOrWhiteSpace(e.SourceId) && !string.IsNullOrWhiteSpace(e.Code))
                .Select(e => new SymbolExternalCode
                {
                    SourceId = e.SourceId!.Trim().ToLowerInvariant(),
                    Code = e.Code!.Trim().ToUpperInvariant(),
                    Note = e.Note,
                })
                .ToList(),
            DataSources = (dto.DataSources ?? [])
                .Where(d => !string.IsNullOrWhiteSpace(d.SymbolCode))
                .Select(d => new SymbolDataSourceEntry
                {
                    Priority = d.Priority,
                    SourceType = ParseDataSourceType(d.SourceType),
                    SymbolCode = d.SymbolCode!.Trim().ToUpperInvariant(),
                    Enabled = d.Enabled,
                })
                .OrderBy(d => d.Priority)
                .ToList(),
            ExecutionMappings = (dto.ExecutionMappings ?? [])
                .Where(e => !string.IsNullOrWhiteSpace(e.AdapterId) && !string.IsNullOrWhiteSpace(e.SymbolCode))
                .Select(e => new SymbolExecutionMapping
                {
                    AdapterId = e.AdapterId!.Trim().ToLowerInvariant(),
                    SymbolCode = e.SymbolCode!.Trim().ToUpperInvariant(),
                    Exchange = string.IsNullOrWhiteSpace(e.Exchange) ? null : e.Exchange.Trim().ToUpperInvariant(),
                })
                .ToList(),
            MergeMode = ParseMergeMode(dto.MergeMode),
        };
    }

    public static SourceMappingDto FromSourceMapping(SymbolSourceMapping mapping) => new()
    {
        ExternalCodes = mapping.ExternalCodes
            .Select(e => new ExternalCodeDto { SourceId = e.SourceId, Code = e.Code, Note = e.Note })
            .ToList(),
        DataSources = mapping.DataSources
            .Select(d => new DataSourceDto
            {
                Priority = d.Priority,
                SourceType = d.SourceType.ToString(),
                SymbolCode = d.SymbolCode,
                Enabled = d.Enabled,
            })
            .ToList(),
        ExecutionMappings = mapping.ExecutionMappings
            .Select(e => new ExecutionMappingDto
            {
                AdapterId = e.AdapterId,
                SymbolCode = e.SymbolCode,
                Exchange = e.Exchange,
            })
            .ToList(),
        MergeMode = mapping.MergeMode.ToString(),
    };

    private static SymbolDataSourceType ParseDataSourceType(string? raw) =>
        Enum.TryParse<SymbolDataSourceType>(raw, ignoreCase: true, out var value)
            ? value
            : SymbolDataSourceType.LocalSymbol;

    private static SymbolDataMergeMode ParseMergeMode(string? raw) =>
        Enum.TryParse<SymbolDataMergeMode>(raw, ignoreCase: true, out var value)
            ? value
            : SymbolDataMergeMode.MergeByPriority;
}