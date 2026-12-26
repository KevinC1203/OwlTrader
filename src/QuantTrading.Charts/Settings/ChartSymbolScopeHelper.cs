namespace QuantTrading.Charts.Settings;

using QuantTrading.Abstractions;
using QuantTrading.Strategy.Execution;

/// <summary>
/// Maps chart canonical symbols to related execution / broker instrument aliases for on-chart trading overlays.
/// </summary>
public static class ChartSymbolScopeHelper
{
    public static ChartSymbolScopeDto? TryBuildScope(
        SymbolSettingsStore? store,
        string? chartSymbol,
        DateTimeOffset asOfUtc,
        IDataCatalog? metricsCatalog = null)
    {
        if (store is null || string.IsNullOrWhiteSpace(chartSymbol))
        {
            return null;
        }

        var chart = chartSymbol.Trim();
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { chart };
        var executable = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentId(
            store,
            chart,
            asOfUtc,
            metricsCatalog: metricsCatalog);
        if (!string.IsNullOrWhiteSpace(executable))
        {
            aliases.Add(executable);
        }

        var marketData = SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(
            store,
            chart,
            asOfUtc,
            metricsCatalog);
        if (!string.IsNullOrWhiteSpace(marketData))
        {
            aliases.Add(marketData);
        }

        if (store.TryGet(chart) is { ExecutionSymbol: { Length: > 0 } configuredExecution })
        {
            aliases.Add(configuredExecution);
        }

        var mapper = store.CreateCanonicalMapper();
        var mapping = mapper.GetEffectiveMapping(chart);
        foreach (var execution in mapping.ExecutionMappings)
        {
            if (!string.IsNullOrWhiteSpace(execution.SymbolCode))
            {
                aliases.Add(execution.SymbolCode);
            }
        }

        foreach (var external in mapping.ExternalCodes)
        {
            if (!string.IsNullOrWhiteSpace(external.Code))
            {
                aliases.Add(external.Code);
            }
        }

        foreach (var source in mapping.DataSources.Where(d => d.Enabled))
        {
            if (!string.IsNullOrWhiteSpace(source.SymbolCode))
            {
                aliases.Add(source.SymbolCode);
            }
        }

        if (store.TryGet(chart) is { IsContinuous: true, ContinuousConfig.RootSymbol: { Length: > 0 } root })
        {
            aliases.Add(root);
            var active = store.CreateContinuousResolver(metricsCatalog).ResolveActiveContract(store.GetRequired(chart), asOfUtc);
            if (!string.IsNullOrWhiteSpace(active.OutrightInstrumentId))
            {
                aliases.Add(active.OutrightInstrumentId);
            }

            if (!string.IsNullOrWhiteSpace(active.BrokerMarketDataSymbol))
            {
                aliases.Add(active.BrokerMarketDataSymbol);
            }
        }

        return new ChartSymbolScopeDto(chart, aliases.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList(), executable);
    }

    public static bool SymbolBelongsToChart(string instrumentSymbol, ChartSymbolScopeDto? scope)
    {
        if (string.IsNullOrWhiteSpace(instrumentSymbol))
        {
            return false;
        }

        var symbol = instrumentSymbol.Trim();
        if (scope is not null
            && scope.Aliases.Any(a => string.Equals(a, symbol, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (scope is null)
        {
            return false;
        }

        if (IsStockSymbol(symbol) && IsStockSymbol(scope.ChartSymbol))
        {
            return string.Equals(symbol, scope.ChartSymbol, StringComparison.OrdinalIgnoreCase);
        }

        if (IsExplicitOutright(symbol) && IsExplicitOutright(scope.ChartSymbol))
        {
            return string.Equals(symbol, scope.ChartSymbol, StringComparison.OrdinalIgnoreCase);
        }

        var chartProduct = ContinuousContractResolver.MapToProductCode(scope.ChartSymbol);
        var symProduct = ContinuousContractResolver.MapToProductCode(symbol);
        if (string.IsNullOrWhiteSpace(chartProduct) || string.IsNullOrWhiteSpace(symProduct))
        {
            return false;
        }

        return string.Equals(chartProduct, symProduct, StringComparison.OrdinalIgnoreCase)
            && (IsExplicitOutright(symbol) || BarStorageInstrumentResolverShim.IsBrokerMonthContract(symbol));
    }

    private static bool IsStockSymbol(string symbol) =>
        symbol.Length > 0 && symbol.All(char.IsDigit);

    private static bool IsExplicitOutright(string symbol)
    {
        var dash = symbol.IndexOf('-', StringComparison.Ordinal);
        return dash > 0 && dash < symbol.Length - 1;
    }

    /// <summary>Shim avoids Charts → Backtest reference; mirrors broker month detection.</summary>
    private static class BarStorageInstrumentResolverShim
    {
        public static bool IsBrokerMonthContract(string code)
        {
            if (code.Length < 4)
            {
                return false;
            }

            var c = code[^2];
            return c is >= 'A' and <= 'L' && char.IsDigit(code[^1]);
        }
    }
}

public sealed record ChartSymbolScopeDto(
    string ChartSymbol,
    IReadOnlyList<string> Aliases,
    string? ExecutableSymbol);