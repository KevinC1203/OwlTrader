namespace QuantTrading.Charts.Settings;

using QuantTrading.DataCatalog.Storage;
using QuantTrading.Domain;

public static class TaiwanFuturesSourceMappingDefaults
{
    private static readonly Dictionary<string, SymbolSourceMapping> ByCanonical =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["TX"] = BuildRoot("TX", "TXF", localTaifex: "TX"),
            ["MTX"] = BuildRoot("MTX", "MXF", localTaifex: "MTX"),
            ["TMF"] = BuildRoot("TMF", "TMF", localTaifex: "TMF"),
            ["EX"] = BuildRoot("EX", "EXF", localTaifex: "EX"),
            ["FX"] = BuildRoot("FX", "FXF", localTaifex: "FX"),
            ["TX_CONT"] = BuildContinuous("TX", "TXF"),
            ["MTX_CONT"] = BuildContinuous("MTX", "MXF"),
        };

    public static bool TryGet(string canonicalSymbol, out SymbolSourceMapping mapping) =>
        ByCanonical.TryGetValue(canonicalSymbol.Trim(), out mapping!);

    public static SymbolSourceMapping ResolveForSymbol(string canonicalSymbol, SymbolDefinition? definition)
    {
        if (definition is { StorageSourceId: { Length: > 0 } storage }
            && !string.Equals(
                CatalogDataSourceIds.Normalize(storage),
                CatalogDataSourceIds.Taifex,
                StringComparison.OrdinalIgnoreCase))
        {
            return new SymbolSourceMapping();
        }

        if (TryGet(canonicalSymbol, out var preset))
        {
            return preset;
        }

        if (definition is { IsContinuous: true, ContinuousConfig.RootSymbol: { Length: > 0 } root })
        {
            var prefix = definition.ContinuousConfig.ContractCodePrefix ?? root;
            if (TryGet($"{root}_CONT", out preset))
            {
                return preset with
                {
                    ExternalCodes =
                    [
                        new SymbolExternalCode { SourceId = "taifex", Code = root },
                        new SymbolExternalCode { SourceId = "fubon", Code = prefix },
                    ],
                };
            }

            return BuildContinuous(root, prefix);
        }

        return new SymbolSourceMapping();
    }

    private static SymbolSourceMapping BuildRoot(string taifexCode, string fubonCode, string localTaifex) =>
        new()
        {
            ExternalCodes =
            [
                new SymbolExternalCode { SourceId = "taifex", Code = taifexCode },
                new SymbolExternalCode { SourceId = "fubon", Code = fubonCode },
            ],
            DataSources =
            [
                new SymbolDataSourceEntry
                {
                    Priority = 1,
                    SourceType = SymbolDataSourceType.LocalTaifexRpt,
                    SymbolCode = localTaifex,
                    Enabled = true,
                },
                new SymbolDataSourceEntry
                {
                    Priority = 2,
                    SourceType = SymbolDataSourceType.BrokerFubon,
                    SymbolCode = fubonCode,
                    Enabled = true,
                },
            ],
            ExecutionMappings =
            [
                new SymbolExecutionMapping
                {
                    AdapterId = "fubon",
                    SymbolCode = fubonCode,
                    Exchange = "TAIFEX",
                },
            ],
            MergeMode = SymbolDataMergeMode.MergeByPriority,
        };

    private static SymbolSourceMapping BuildContinuous(string root, string fubonPrefix) =>
        new()
        {
            ExternalCodes =
            [
                new SymbolExternalCode { SourceId = "taifex", Code = root },
                new SymbolExternalCode { SourceId = "fubon", Code = fubonPrefix },
            ],
            DataSources =
            [
                new SymbolDataSourceEntry
                {
                    Priority = 1,
                    SourceType = SymbolDataSourceType.LocalTaifexRpt,
                    SymbolCode = root,
                    Enabled = true,
                },
                new SymbolDataSourceEntry
                {
                    Priority = 2,
                    SourceType = SymbolDataSourceType.BrokerFubon,
                    SymbolCode = fubonPrefix,
                    Enabled = true,
                },
            ],
            ExecutionMappings =
            [
                new SymbolExecutionMapping
                {
                    AdapterId = "fubon",
                    SymbolCode = fubonPrefix,
                    Exchange = "TAIFEX",
                },
            ],
            MergeMode = SymbolDataMergeMode.MergeByPriority,
        };
}