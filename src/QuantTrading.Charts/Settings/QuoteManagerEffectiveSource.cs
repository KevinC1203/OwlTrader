namespace QuantTrading.Charts.Settings;

using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

/// <summary>
/// Resolves a single (source, code) storage slot per QuoteManager rules.
/// </summary>
public static class QuoteManagerEffectiveSource
{
    public sealed record Slot(string SourceId, string Code, string? ExecutionSymbol);

    public static Slot Resolve(SymbolDefinition? definition, SymbolSourceMapping mapping, string canonicalSymbol)
    {
        var symbol = (definition?.Symbol ?? canonicalSymbol).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(symbol))
        {
            throw new InvalidOperationException("Symbol is required.");
        }

        var sourceId = ResolveStorageSourceId(definition, mapping);
        var code = ResolveStorageCode(definition, mapping, symbol, sourceId);
        var execution = ResolveExecutionSymbol(definition, mapping);
        return new Slot(sourceId, code, execution);
    }

    /// <summary>Single canonical resolver for QuoteManager storage partition (custom / fubon / taifex).</summary>
    public static string ResolveEffectiveStorageSourceId(SymbolDefinition? definition, SymbolSourceMapping mapping) =>
        ResolveStorageSourceId(definition, mapping);

    public static string ResolveStorageSourceId(SymbolDefinition? definition, SymbolSourceMapping mapping)
    {
        if (!string.IsNullOrWhiteSpace(definition?.StorageSourceId))
        {
            return CatalogDataSourceIds.Normalize(definition.StorageSourceId);
        }

        var primary = mapping.DataSources.Where(d => d.Enabled).OrderBy(d => d.Priority).FirstOrDefault();
        if (primary is not null)
        {
            return ResolveSourceIdFromEntry(primary);
        }

        return CatalogDataSourceIds.Custom;
    }

    public static string ResolveStorageCode(
        SymbolDefinition? definition,
        SymbolSourceMapping mapping,
        string canonicalSymbol,
        string sourceId)
    {
        var primary = mapping.DataSources.Where(d => d.Enabled).OrderBy(d => d.Priority).FirstOrDefault();
        if (primary is not null
            && string.Equals(ResolveSourceIdFromEntry(primary), sourceId, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(primary.SymbolCode))
        {
            return primary.SymbolCode.Trim().ToUpperInvariant();
        }

        foreach (var ext in mapping.ExternalCodes)
        {
            if (string.Equals(CatalogDataSourceIds.Normalize(ext.SourceId), sourceId, StringComparison.OrdinalIgnoreCase))
            {
                return ext.Code.Trim().ToUpperInvariant();
            }
        }

        return canonicalSymbol.Trim().ToUpperInvariant();
    }

    public static string? ResolveExecutionSymbol(SymbolDefinition? definition, SymbolSourceMapping mapping)
    {
        if (!string.IsNullOrWhiteSpace(definition?.ExecutionSymbol))
        {
            return definition.ExecutionSymbol.Trim().ToUpperInvariant();
        }

        return mapping.ExecutionMappings.FirstOrDefault()?.SymbolCode?.Trim().ToUpperInvariant();
    }

    public static SymbolSourceMapping ToSingleSourceMapping(
        SymbolDefinition? definition,
        SymbolSourceMapping legacy,
        string? canonicalSymbol = null)
    {
        var symbol = (canonicalSymbol ?? definition?.Symbol ?? string.Empty).Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(symbol))
        {
            symbol = legacy.DataSources
                .Where(d => d.Enabled)
                .OrderBy(d => d.Priority)
                .Select(d => d.SymbolCode.Trim().ToUpperInvariant())
                .FirstOrDefault() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(symbol))
        {
            throw new InvalidOperationException("Symbol is required.");
        }

        var slot = Resolve(definition, legacy, symbol);
        var sourceType = CatalogDataSourceIds.Normalize(slot.SourceId) switch
        {
            CatalogDataSourceIds.Fubon => SymbolDataSourceType.BrokerFubon,
            CatalogDataSourceIds.Taifex => SymbolDataSourceType.LocalTaifexRpt,
            _ => SymbolDataSourceType.LocalSymbol,
        };

        var execution = new List<SymbolExecutionMapping>();
        if (!string.IsNullOrWhiteSpace(slot.ExecutionSymbol))
        {
            execution.Add(new SymbolExecutionMapping
            {
                AdapterId = "fubon",
                SymbolCode = slot.ExecutionSymbol!,
            });
        }
        else if (legacy.ExecutionMappings.Count > 0)
        {
            execution = legacy.ExecutionMappings.ToList();
        }

        var external = legacy.ExternalCodes.Count > 0
            ? legacy.ExternalCodes.ToList()
            :
            [
                new SymbolExternalCode
                {
                    SourceId = slot.SourceId,
                    Code = slot.Code,
                },
            ];

        return new SymbolSourceMapping
        {
            ExternalCodes = external,
            DataSources =
            [
                new SymbolDataSourceEntry
                {
                    Priority = 1,
                    SourceType = sourceType,
                    SymbolCode = slot.Code,
                    Enabled = true,
                },
            ],
            ExecutionMappings = execution.Count > 0 ? execution : legacy.ExecutionMappings.ToList(),
            MergeMode = SymbolDataMergeMode.MergeByPriority,
        };
    }

    public static SymbolDefinition ApplyDictionaryAndRoot(
        SymbolDefinition input,
        SymbolDictionaryEntry? dictionary,
        bool overrideEmptyOnly = true)
    {
        var parsed = QuoteManagerSymbolParser.Parse(input.Symbol);
        var root = string.IsNullOrWhiteSpace(input.SymbolRoot)
            ? (input.IsContinuous && input.ContinuousConfig is not null
                ? input.ContinuousConfig.RootSymbol
                : parsed.SymbolRoot)
            : input.SymbolRoot!.Trim().ToUpperInvariant();

        var result = input with
        {
            SymbolRoot = root,
            StorageSourceId = string.IsNullOrWhiteSpace(input.StorageSourceId)
                ? input.StorageSourceId
                : CatalogDataSourceIds.Normalize(input.StorageSourceId),
        };

        if (dictionary is null)
        {
            return result;
        }

        return result with
        {
            Exchange = ShouldInherit(result.Exchange, dictionary.Exchange, overrideEmptyOnly) ? dictionary.Exchange : result.Exchange,
            Currency = ShouldInherit(result.Currency, dictionary.Currency, overrideEmptyOnly) ? dictionary.Currency : result.Currency,
            AssetClass = overrideEmptyOnly && result.AssetClass != SymbolAssetClass.Futures
                ? result.AssetClass
                : dictionary.AssetClass,
            PriceScaleDenominator = ShouldInheritNumeric(result.PriceScaleDenominator, dictionary.PriceScaleDenominator, overrideEmptyOnly)
                ? dictionary.PriceScaleDenominator
                : result.PriceScaleDenominator,
            MinMovement = ShouldInheritNumeric(result.MinMovement, dictionary.MinMovement, overrideEmptyOnly)
                ? dictionary.MinMovement
                : result.MinMovement,
            BigPointValue = ShouldInheritDecimal(result.BigPointValue, dictionary.BigPointValue, overrideEmptyOnly)
                ? dictionary.BigPointValue
                : result.BigPointValue,
            SessionTimeZone = ShouldInherit(result.SessionTimeZone, dictionary.SessionTimeZone, overrideEmptyOnly)
                ? dictionary.SessionTimeZone
                : result.SessionTimeZone,
            Sessions = result.Sessions.Count == 0 || !overrideEmptyOnly ? dictionary.Sessions : result.Sessions,
        };
    }

    private static bool ShouldInherit(string? current, string next, bool emptyOnly) =>
        !emptyOnly || string.IsNullOrWhiteSpace(current);

    private static bool ShouldInheritNumeric(int current, int next, bool emptyOnly) =>
        !emptyOnly || current <= 0;

    private static bool ShouldInheritDecimal(decimal current, decimal next, bool emptyOnly) =>
        !emptyOnly || current <= 0;

    private static string ResolveSourceIdFromEntry(SymbolDataSourceEntry source) =>
        source.SourceType switch
        {
            SymbolDataSourceType.LocalTaifexRpt => CatalogDataSourceIds.Taifex,
            SymbolDataSourceType.BrokerFubon => CatalogDataSourceIds.Fubon,
            SymbolDataSourceType.LocalSymbol => CatalogDataSourceIds.Custom,
            _ => CatalogDataSourceIds.Custom,
        };
}