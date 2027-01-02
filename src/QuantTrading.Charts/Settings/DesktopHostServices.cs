namespace QuantTrading.Charts.Settings;

using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Application;
using QuantTrading.Charts.Scanner;
using QuantTrading.Strategy;

public sealed class DesktopHostServices
{
    public required DesktopSettingsService Settings { get; init; }

    public required DesktopRuntimeService Runtime { get; init; }

    public IRuntimeLogSink? RuntimeLogs { get; init; }

    public required IDesktopSecretStore Secrets { get; init; }

    public required INativeFileDialog FileDialog { get; init; }

    public MarketDataCatalogApplicationService? MarketData { get; init; }

    public DesktopRiskAlertService? RiskAlerts { get; init; }

    public IBrokerSymbolSpecProvider? BrokerSymbolSpec { get; init; }

    public BrokerProfileService? BrokerProfiles { get; init; }

    public SymbolMappingStore? SymbolMappings { get; init; }

    public StrategyCatalog? StrategyCatalog { get; init; }

    public ScannerStrategyLiveService? ScannerLive { get; init; }
}
