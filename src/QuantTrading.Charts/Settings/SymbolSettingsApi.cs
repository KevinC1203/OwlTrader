namespace QuantTrading.Charts.Settings;

using System.Text.Json;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public static class SymbolSettingsApi
{
    public static SymbolSettingsJson.SymbolDto DeserializeSymbolDto(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException("Request body is required.");
        }

        try
        {
            return JsonSerializer.Deserialize<SymbolSettingsJson.SymbolDto>(json, SymbolSettingsJson.Options)
                ?? throw new InvalidDataException("Request body is required.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid JSON: {ex.Message}", ex);
        }
    }

    public static async Task<SymbolSettingsJson.SymbolDto> DeserializeSymbolDtoAsync(Stream body, CancellationToken cancellationToken)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (doc.RootElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                throw new InvalidDataException("Request body is required.");
            }

            return doc.Deserialize<SymbolSettingsJson.SymbolDto>(SymbolSettingsJson.Options)
                ?? throw new InvalidDataException("Request body is required.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid JSON: {ex.Message}", ex);
        }
    }
    public static object ListSymbols(SymbolSettingsStore store)
    {
        var resolver = store.CreateContinuousResolver();
        return new
        {
            symbols = store.List().Select(s => ToApiSymbol(s, store, resolver)).ToList(),
        };
    }

    public static object GetSymbol(SymbolSettingsStore store, string symbol)
    {
        var def = store.GetRequired(symbol);
        return ToApiSymbol(def, store, store.CreateContinuousResolver());
    }

    public static SymbolDefinition ParseAndValidate(SymbolSettingsJson.SymbolDto dto)
    {
        try
        {
            var domain = SymbolSettingsJson.ToDomain(dto, builtIn: false);
            SymbolSettingsStore.Validate(domain);
            return domain;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            throw new InvalidDataException(ex.Message, ex);
        }
    }

    public static object PreviewRollover(SymbolSettingsStore store, SymbolSettingsJson.SymbolDto dto)
    {
        var def = ParseAndValidate(dto);
        if (!def.IsContinuous || def.ContinuousConfig is null)
        {
            throw new InvalidDataException("Preview requires a continuous futures configuration.");
        }

        var resolver = store.CreateContinuousResolver();
        var asOf = DateTimeOffset.UtcNow;
        var active = resolver.ResolveActiveContract(def, asOf);
        var schedule = resolver.GetUpcomingRollovers(def, DateOnly.FromDateTime(asOf.Date), 6);
        return new
        {
            activeContract = active,
            upcomingRollovers = schedule,
        };
    }

    private static object ToApiSymbol(
        SymbolDefinition def,
        SymbolSettingsStore store,
        SymbolContinuousContractResolver resolver)
    {
        object? active = null;
        if (def.IsContinuous)
        {
            try
            {
                active = resolver.ResolveActiveContract(def, DateTimeOffset.UtcNow);
            }
            catch (InvalidOperationException)
            {
            }
        }

        return new
        {
            symbol = def.Symbol,
            displayName = def.DisplayName,
            description = def.Description,
            assetClass = def.AssetClass.ToString(),
            exchange = def.Exchange,
            priceScaleDenominator = def.PriceScaleDenominator,
            minMovement = def.MinMovement,
            tickSize = def.TickSize,
            bigPointValue = def.BigPointValue,
            currency = def.Currency,
            sessionTimeZone = def.SessionTimeZone,
            sessions = def.Sessions.Select(SymbolSettingsJson.FromSession).ToList(),
            isContinuous = def.IsContinuous,
            continuousConfig = def.ContinuousConfig is null ? null : SymbolSettingsJson.FromContinuous(def.ContinuousConfig),
            isBuiltIn = def.IsBuiltIn,
            activeContract = active,
            storageSourceId = QuoteManagerEffectiveSource.ResolveEffectiveStorageSourceId(
                def,
                store.GetEffectiveSourceMapping(def.Symbol)),
            symbolRoot = def.SymbolRoot ?? QuoteManagerSymbolParser.InferSymbolRoot(def.Symbol),
            executionSymbol = def.ExecutionSymbol,
            symbolDictionaryInherited = store.Dictionary?.TryGet(def.SymbolRoot ?? QuoteManagerSymbolParser.InferSymbolRoot(def.Symbol)) is not null,
            customFuturesSymbolCode = def.IsContinuous ? CustomFuturesSymbolCodeEncoder.Encode(def) : null,
            sourceMapping = SymbolSettingsJson.FromSourceMapping(store.GetEffectiveSourceMapping(def.Symbol)),
        };
    }

    public static object GetSourceMapping(SymbolSettingsStore store, string symbol)
    {
        _ = store.GetRequired(symbol);
        return new
        {
            symbol = symbol.Trim().ToUpperInvariant(),
            mapping = SymbolSettingsJson.FromSourceMapping(store.GetEffectiveSourceMapping(symbol)),
            hasStoredOverride = store.TryGetStoredSourceMapping(symbol) is not null,
        };
    }

    public static SymbolSourceMapping ParseSourceMapping(SymbolSettingsJson.SourceMappingDto dto) =>
        SymbolSettingsJson.ToSourceMapping(dto);

    public static async Task<SymbolSettingsJson.SourceMappingDto> DeserializeSourceMappingDtoAsync(
        Stream body,
        CancellationToken cancellationToken)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
            return doc.Deserialize<SymbolSettingsJson.SourceMappingDto>(SymbolSettingsJson.Options)
                ?? throw new InvalidDataException("Request body is required.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Invalid JSON: {ex.Message}", ex);
        }
    }

    public static object ToDictionaryApi(SymbolDictionaryEntry entry) => new
    {
        symbolRoot = entry.SymbolRoot,
        displayName = entry.DisplayName,
        assetClass = entry.AssetClass.ToString(),
        exchange = entry.Exchange,
        currency = entry.Currency,
        priceScaleDenominator = entry.PriceScaleDenominator,
        minMovement = entry.MinMovement,
        bigPointValue = entry.BigPointValue,
        sessionTimeZone = entry.SessionTimeZone,
        sessions = entry.Sessions.Select(SymbolSettingsJson.FromSession).ToList(),
        contractCodePrefix = entry.ContractCodePrefix,
        monthCodeScheme = FuturesContractFormatJson.FormatMonthCodeScheme(entry.MonthCodeScheme),
        yearFormat = FuturesContractFormatJson.FormatYearFormat(entry.YearFormat),
    };

    public static async Task<SymbolDictionaryEntry> DeserializeDictionaryEntryAsync(
        Stream body,
        string rootFromRoute,
        CancellationToken cancellationToken)
    {
        using var doc = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
        var dto = doc.Deserialize<DictionaryEntryDto>(SymbolSettingsJson.Options)
            ?? throw new InvalidDataException("Request body is required.");
        var root = string.IsNullOrWhiteSpace(dto.SymbolRoot) ? rootFromRoute : dto.SymbolRoot;
        return new SymbolDictionaryEntry
        {
            SymbolRoot = root.Trim().ToUpperInvariant(),
            DisplayName = dto.DisplayName,
            AssetClass = Enum.TryParse<SymbolAssetClass>(dto.AssetClass, ignoreCase: true, out var ac)
                ? ac
                : SymbolAssetClass.Futures,
            Exchange = string.IsNullOrWhiteSpace(dto.Exchange) ? "TAIFEX" : dto.Exchange.Trim().ToUpperInvariant(),
            Currency = string.IsNullOrWhiteSpace(dto.Currency) ? "TWD" : dto.Currency.Trim().ToUpperInvariant(),
            PriceScaleDenominator = dto.PriceScaleDenominator <= 0 ? 1 : dto.PriceScaleDenominator,
            MinMovement = dto.MinMovement <= 0 ? 1 : dto.MinMovement,
            BigPointValue = dto.BigPointValue,
            SessionTimeZone = string.IsNullOrWhiteSpace(dto.SessionTimeZone) ? "Asia/Taipei" : dto.SessionTimeZone,
            Sessions = (dto.Sessions ?? []).Select(SymbolSettingsJson.ToSession).ToList(),
            ContractCodePrefix = dto.ContractCodePrefix,
            MonthCodeScheme = FuturesContractFormatJson.ParseMonthCodeScheme(dto.MonthCodeScheme),
            YearFormat = FuturesContractFormatJson.ParseYearFormat(dto.YearFormat),
        };
    }

    public static async Task<SymbolListImportPayload> DeserializeSymbolListImportAsync(
        Stream body,
        CancellationToken cancellationToken)
    {
        using var doc = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken).ConfigureAwait(false);
        var payload = doc.Deserialize<SymbolListImportPayload>(SymbolSettingsJson.Options)
            ?? throw new InvalidDataException("Request body is required.");
        if (payload.Rows.Count == 0)
        {
            throw new InvalidDataException("At least one symbol row is required.");
        }

        return payload;
    }

    private sealed class DictionaryEntryDto
    {
        public string? SymbolRoot { get; init; }

        public string? DisplayName { get; init; }

        public string? AssetClass { get; init; }

        public string? Exchange { get; init; }

        public string? Currency { get; init; }

        public int PriceScaleDenominator { get; init; }

        public int MinMovement { get; init; }

        public decimal BigPointValue { get; init; }

        public string? SessionTimeZone { get; init; }

        public List<SymbolSettingsJson.SessionDto>? Sessions { get; init; }

        public string? ContractCodePrefix { get; init; }

        public string? MonthCodeScheme { get; init; }

        public string? YearFormat { get; init; }
    }
}

public sealed class SymbolListImportPayload
{
    public string? DefaultDataSource { get; init; }

    public List<SymbolListImportRow> Rows { get; init; } = [];
}