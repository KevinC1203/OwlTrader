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
}