namespace QuantTrading.Charts;

using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Application;
using QuantTrading.Charts.Logging;
using QuantTrading.Charts.Scanner;
using QuantTrading.Charts.Settings;
using QuantTrading.DataCatalog;
using QuantTrading.Strategy;
using QuantTrading.Strategy.Roslyn;
using QuantTrading.TradingCalendar;

public static class ChartHostFactory
{
    public static ScannerWsPoolHealthDto MapFubonPoolHealth(FubonWebSocketPoolHealth health)
    {
        ArgumentNullException.ThrowIfNull(health);
        return new ScannerWsPoolHealthDto(
            ActiveShards: health.ActiveShards,
            MaxShards: health.MaxShards,
            TotalSubscriptions: health.TotalSubscriptions,
            CapacitySubscriptions: health.CapacitySubscriptions,
            Shards: health.Shards
                .Select(s => new ScannerWsShardHealthDto(
                    s.ShardIndex,
                    s.State,
                    s.SubscriptionCount,
                    s.MaxSubscriptions,
                    s.LastMessageUtc,
                    s.ReconnectCount))
                .ToList());
    }

    public static ScannerWsPoolHealthDto MapMarketDataPoolHealth(MarketDataPoolHealthSnapshot health)
    {
        ArgumentNullException.ThrowIfNull(health);
        return new ScannerWsPoolHealthDto(
            ActiveShards: health.ActiveShards,
            MaxShards: health.MaxShards,
            TotalSubscriptions: health.TotalSubscriptions,
            CapacitySubscriptions: health.CapacitySubscriptions,
            Shards: health.Shards
                .Select(static s => new ScannerWsShardHealthDto(
                    s.ShardIndex,
                    s.State,
                    s.SubscriptionCount,
                    s.MaxSubscriptions,
                    s.LastMessageUtc,
                    s.ReconnectCount))
                .ToList());
    }

    public static Func<QuantTrading.Domain.InstrumentId, decimal> CreateScannerPointValueResolver(
        TaifexMarketDataSpecLookup specLookup)
    {
        ArgumentNullException.ThrowIfNull(specLookup);
        return instrumentId => specLookup.TryGetMultiplierForInstrument(instrumentId) ?? 0m;
    }

    public static IReadOnlyList<string> FilterScannerCatalogSymbols(IEnumerable<LocalCatalogInstrument> instruments)
    {
        ArgumentNullException.ThrowIfNull(instruments);
        return instruments
            .Where(static i => !i.Continuous
                && string.Equals(i.AssetClass, nameof(QuantTrading.Domain.AssetClass.Future), StringComparison.OrdinalIgnoreCase))
            .Select(static i => i.InstrumentId)
            .ToList();
    }

    public static ChartLoopbackHost Create(
        TradingApplicationService trading,
        string repoRoot,
        string chartsDistDirectory,
        string? instrumentsConfigPath = null)
    {
        return CreateCore(trading, repoRoot, chartsDistDirectory, instrumentsConfigPath, catalogConfigPath: null, desktop: null);
    }

    public static ChartLoopbackHost CreateDesktop(
        TradingApplicationService trading,
        string repoRoot,
        string chartsDistDirectory,
        INativeFileDialog fileDialog,
        IDesktopSecretStore? secretStore = null,
        string? configRootDirectory = null,
        IFubonQuoteGateway? quoteGateway = null,
        Func<ScannerWsPoolHealthDto?>? wsPoolHealthProvider = null,
        bool enableLiveCalendarSpreadOrders = false)
    {
        ArgumentNullException.ThrowIfNull(trading);
        ArgumentNullException.ThrowIfNull(fileDialog);
        var layout = new DesktopConfigLayout(configRootDirectory ?? DesktopConfigLayout.DefaultRootDirectory(), repoRoot);
        var settings = new DesktopSettingsService(layout);
        var secrets = secretStore ?? DesktopSecretStoreFactory.CreateDefault();
        var runtimeLogs = new RuntimeLogStore();
        var brokerProfiles = new BrokerProfileService(layout, secrets);
        var symbolMappings = new SymbolMappingStore(layout);
        var runtime = new DesktopRuntimeService(
            trading,
            settings,
            secrets,
            repoRoot,
            runtimeLogs,
            brokerProfiles,
            symbolMappings);
        var catalogOptions = CatalogImportApplicationService.LoadCatalogOptions(layout.CatalogPath, repoRoot);
        var riskAlerts = new DesktopRiskAlertService(trading, settings, runtimeLogs);
        var marketDepth = new ChartMarketDepthCache();
        IFubonQuoteGateway gateway = quoteGateway ?? new FubonNeoQuoteGateway(
            symbols =>
            {
                var kernel = trading.TryGetActiveKernel();
                if (kernel?.DataEngine is QuantTrading.DataEngine.DataEngine dataEngine)
                {
                    foreach (var symbol in symbols)
                    {
                        dataEngine.NotifyMarketDataReconnect(new QuantTrading.Domain.InstrumentId(symbol));
                    }
                }
            },
            circuitReason =>
            {
                riskAlerts.EnsureWired();
                try
                {
                    riskAlerts.TripKillSwitch($"Quote reconnect circuit open: {circuitReason}");
                }
                catch
                {
                }
            },
            snap => marketDepth.Update(snap));
        var marketData = new MarketDataCatalogApplicationService(
            catalogOptions,
            layout.InstrumentsCatalogPath,
            Path.Combine(repoRoot, "docs", "config"),
            gateway,
            () => trading.IsRuntimeActive);
        var brokerSymbolSpec = new FubonNeoBrokerSymbolSpecProvider(gateway);
        var strategiesDirectory = Path.Combine(layout.RepoRoot, "strategies");
        var strategyCatalog = new StrategyCatalog(new RoslynStrategyLoader(strategiesDirectory));
        strategyCatalog.Refresh();
        var scannerStore = ScannerStrategyStore.ForDirectory(layout.RootDirectory);
        var resolvedInstrumentsPath = settings.ResolveInstrumentsPath()
            ?? Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json");
        var scannerSpecLookup = TaifexMarketDataSpecLookup.Load(resolvedInstrumentsPath);
        Func<ScannerWsPoolHealthDto?> effectivePoolHealthProvider = wsPoolHealthProvider ?? (() =>
        {
            var snapshot = trading.TryGetMarketDataPoolHealth();
            return snapshot is null ? null : MapMarketDataPoolHealth(snapshot);
        });
        var scannerLive = new ScannerStrategyLiveService(
            store: scannerStore,
            strategyCatalog: strategyCatalog,
            trading: trading,
            catalogSymbolProvider: () => FilterScannerCatalogSymbols(marketData.LocalCatalog.List()),
            wsPoolHealthProvider: effectivePoolHealthProvider,
            enableLiveCalendarSpreadOrdersProvider: () => enableLiveCalendarSpreadOrders,
            isAccountConnectedProvider: accountId =>
            {
                if (!trading.IsMultiBrokerLiveRuntimeActive)
                {
                    return false;
                }

                var clientId = trading.TryGetExecutionClientId(new QuantTrading.Domain.AccountId(accountId))?.Value;
                return !string.IsNullOrWhiteSpace(clientId) && brokerProfiles.IsClientConnected(clientId);
            },
            logSink: runtimeLogs,
            pointValueResolver: CreateScannerPointValueResolver(scannerSpecLookup));
        _ = riskAlerts.AddKillSwitchListener(reason => scannerLive.OnGlobalKillSwitchTriggered(reason));
        var desktop = new DesktopHostServices
        {
            Settings = settings,
            Runtime = runtime,
            Secrets = secrets,
            FileDialog = fileDialog,
            MarketData = marketData,
            RiskAlerts = riskAlerts,
            BrokerSymbolSpec = brokerSymbolSpec,
            RuntimeLogs = runtimeLogs,
            BrokerProfiles = brokerProfiles,
            SymbolMappings = symbolMappings,
            StrategyCatalog = strategyCatalog,
            ScannerLive = scannerLive,
        };
        return CreateCore(
            trading,
            repoRoot,
            chartsDistDirectory,
            resolvedInstrumentsPath,
            layout.CatalogPath,
            desktop,
            marketDepth);
    }

    private static ChartLoopbackHost CreateCore(
        TradingApplicationService trading,
        string repoRoot,
        string chartsDistDirectory,
        string? instrumentsConfigPath,
        string? catalogConfigPath,
        DesktopHostServices? desktop,
        ChartMarketDepthCache? marketDepth = null)
    {
        ArgumentNullException.ThrowIfNull(trading);
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(chartsDistDirectory);

        var resolvedCatalogPath = catalogConfigPath ?? CatalogImportApplicationService.DefaultCatalogConfigPath(repoRoot);
        var catalogOptions = CatalogImportApplicationService.LoadCatalogOptions(resolvedCatalogPath, repoRoot);
        var catalog = new ParquetDataCatalog(catalogOptions);
        var instrumentsPath = instrumentsConfigPath
            ?? Path.Combine(repoRoot, "docs", "config", "instruments.taifex.json");
        var registry = ChartInstrumentRegistry.LoadFromFile(instrumentsPath);
        var holidays = TaifexHolidayConfig.LoadForRepository(repoRoot);
        var taifexRollover = TaifexContractRollover.Load(instrumentsPath, holidays);
        var symbolDictionary = new SymbolDictionaryStore(repoRoot);
        var sessionTemplates = new SessionTemplateStore(repoRoot);
        var symbolSettings = new SymbolSettingsStore(
            repoRoot,
            instrumentsPath,
            holidays,
            taifexRollover,
            dictionaryStore: symbolDictionary);
        var runtimeLogs = desktop?.RuntimeLogs ?? new RuntimeLogStore();
        var marketData = desktop?.MarketData;
        var taifexSpecLookup = TaifexMarketDataSpecLookup.Load(instrumentsPath);
        var brokerCatalog = new BrokerSymbolCatalogService(
            desktop?.BrokerSymbolSpec,
            symbolSettings,
            registry,
            marketData,
            taifexSpecLookup);
        var read = new ChartReadService(
            catalog,
            registry,
            marketData is null
                ? null
                : (symbol, interval, from, to, session, ct) =>
                    EnsureHistoryIncludingContinuous(
                        marketData,
                        symbolSettings,
                        symbol,
                        interval,
                        from,
                        to,
                        session,
                        ct),
            marketData is null
                ? null
                : query => SearchLocalCatalog(marketData, query),
            holidays,
            symbolSettings);
        var symbolMappings = desktop?.SymbolMappings;
        var trade = new ChartTradingService(
            trading,
            registry.Search(string.Empty).FirstOrDefault()?.Exchange ?? "TAIFEX")
        {
            DenyStockOrOption = null,
            ResolveOutrightSymbol = symbol => ResolveExecutionSymbol(symbol, symbolSettings, symbolMappings, null, marketData),
            ResolveOutrightSymbolForAccount = (symbol, accountId) =>
            {
                var clientId = TryResolveBrokerClientId(trading, accountId);
                return ResolveExecutionSymbol(symbol, symbolSettings, symbolMappings, clientId, marketData);
            },
            Logs = runtimeLogs,
        };
        var liveHub = new ChartLiveBarHub(
            trading.TryGetActiveKernel,
            marketData is null ? null : marketData.GetLastBar,
            holidays);
        var defaultSymbol = registry.Search(string.Empty).FirstOrDefault()?.Symbol ?? "TX";
        var defaultExchange = registry.Search(string.Empty).FirstOrDefault()?.Exchange ?? "TAIFEX";
        return new ChartLoopbackHost(
            read,
            trade,
            liveHub,
            chartsDistDirectory,
            defaultSymbol,
            defaultExchange,
            desktop,
            symbolSettings,
            brokerCatalog,
            runtimeLogs,
            marketDepth ?? new ChartMarketDepthCache(),
            sessionTemplates,
            desktop?.ScannerLive);
    }

    private static string? TryResolveBrokerClientId(TradingApplicationService trading, string? accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId))
        {
            return null;
        }

        return trading.TryGetExecutionClientId(new QuantTrading.Domain.AccountId(accountId))?.Value;
    }

    private static string? ResolveExecutionSymbol(
        string symbol,
        SymbolSettingsStore symbolSettings,
        SymbolMappingStore? symbolMappings,
        string? brokerClientId,
        MarketDataCatalogApplicationService? marketData)
    {
        var resolved = SymbolSettingsExecutionHelper.TryResolveExecutableInstrumentIdWithBrokerMapping(
            symbolMappings,
            brokerClientId,
            symbolSettings,
            symbol,
            DateTimeOffset.UtcNow,
            metricsCatalog: marketData?.Catalog);
        if (!string.IsNullOrWhiteSpace(resolved))
        {
            return resolved;
        }

        if (marketData is null)
        {
            return null;
        }

        var local = marketData.LocalCatalog.TryGet(symbol);
        if (local?.Product is { Length: > 0 } product
            && local.ContractMonth is { Length: > 0 } month)
        {
            return $"{product}-{month}";
        }

        return null;
    }

    private static async Task EnsureHistoryIncludingContinuous(
        MarketDataCatalogApplicationService marketData,
        SymbolSettingsStore symbolSettings,
        string symbol,
        string interval,
        long fromUtcSeconds,
        long toUtcSeconds,
        string? session,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(session))
        {
            return;
        }

        if (symbolSettings.TryGet(symbol) is { IsContinuous: true } continuousDef)
        {
            await ContinuousFuturesHistoryService.EnsureContinuousHistoryAsync(
                marketData,
                symbolSettings.CreateContinuousResolver(marketData.Catalog),
                continuousDef,
                interval,
                fromUtcSeconds,
                toUtcSeconds,
                session,
                cancellationToken,
                symbolSettings).ConfigureAwait(false);
            return;
        }

        var backfillInstrument = SymbolSettingsExecutionHelper.TryResolveMarketDataInstrumentId(
            symbolSettings,
            symbol,
            DateTimeOffset.UtcNow,
            marketData.Catalog) ?? symbol;
        var slot = symbolSettings.TryResolveBarStorageSlot(symbol);
        await marketData.EnsureHistoryAsync(
                backfillInstrument,
                interval,
                fromUtcSeconds,
                toUtcSeconds,
                session,
                cancellationToken,
                storageSourceId: slot?.StorageSourceId,
                storageSymbolCode: slot?.SymbolCode ?? symbol)
            .ConfigureAwait(false);
    }

    private static IReadOnlyList<ChartSymbolEntry> SearchLocalCatalog(
        MarketDataCatalogApplicationService marketData,
        string query)
    {
        return marketData.LocalCatalog.List()
            .Where(i =>
                string.IsNullOrWhiteSpace(query)
                || i.InstrumentId.Contains(query, StringComparison.OrdinalIgnoreCase)
                || i.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(i => new ChartSymbolEntry(
                i.InstrumentId,
                i.Exchange ?? (string.Equals(i.AssetClass, "Stock", StringComparison.OrdinalIgnoreCase) ? "TWSE" : "TAIFEX"),
                i.Name,
                1m,
                i.AssetClass.ToLowerInvariant()))
            .ToList();
    }
}
