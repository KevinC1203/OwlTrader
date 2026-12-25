namespace QuantTrading.Charts.Settings;

using QuantTrading.Application;
using QuantTrading.Abstractions;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Cache;
using QuantTrading.Core.Kernel;
using QuantTrading.Domain;
using QuantTrading.Risk;
using QuantTrading.Risk.Alerts;

public sealed class DesktopRiskAlertService : IAsyncDisposable
{
    private readonly TradingApplicationService _trading;
    private readonly DesktopSettingsService _settings;
    private readonly IRuntimeLogSink? _logs;
    private AlertDispatcher? _dispatcher;
    private KillSwitchCoordinator? _killSwitch;

    public DesktopRiskAlertService(
        TradingApplicationService trading,
        DesktopSettingsService settings,
        IRuntimeLogSink? logs = null)
    {
        _trading = trading;
        _settings = settings;
        _logs = logs;
    }

    public string AlertsDocumentPath => Path.Combine(_settings.Layout.RootDirectory, "alerts.notifications.json");

    public AlertNotificationDocument LoadAlertsDocument() =>
        AlertNotificationSettings.Load(AlertsDocumentPath);

    public void SaveAlertsDocument(AlertNotificationDocument document) =>
        AlertNotificationSettings.Save(AlertsDocumentPath, document);

    public void EnsureWired()
    {
        _dispatcher ??= AlertNotificationSettings.CreateDispatcher(LoadAlertsDocument());
        if (_trading.TryGetActiveKernel() is not TradingKernel kernel)
        {
            return;
        }

        if (_killSwitch is not null)
        {
            return;
        }

        var limits = RiskLimitsFile.LoadRequired(_settings.Layout.RiskLimitsPath).ToRiskLimits();
        _killSwitch = new KillSwitchCoordinator(
            kernel.RiskEngine,
            kernel.TradingCache,
            cmd => { kernel.Post(cmd); return true; },
            cmd => { kernel.Post(cmd); return true; },
            () => new UtcNanoseconds(kernel.Clock.UtcNowNs),
            () => limits,
            msg => _dispatcher?.Publish(AlertSeverity.Critical, "Kill Switch", msg));
        kernel.SetBrokerConnectionLostHandler(reason => TripKillSwitch($"Broker connection lost: {reason}"));
    }

    public object GetRiskStatus()
    {
        EnsureWired();
        if (_trading.TryGetActiveKernel() is not TradingKernel kernel)
        {
            return new { tradingRuntimeActive = false, killSwitch = new { tripped = false } };
        }

        return new
        {
            tradingRuntimeActive = true,
            tradingEnabled = kernel.RiskEngine.TradingEnabled,
            killSwitch = new
            {
                tripped = kernel.RiskEngine.KillSwitch.IsTripped,
                reason = kernel.RiskEngine.KillSwitch.Reason,
                trippedAtUtc = kernel.RiskEngine.KillSwitch.TrippedAtUtc,
            },
        };
    }

    public KillSwitchFlattenResult TripKillSwitch(string reason)
    {
        EnsureWired();
        if (_killSwitch is null)
        {
            throw new InvalidOperationException("Trading runtime is not active.");
        }

        var result = _killSwitch.Trip(reason);
        _logs.LogSystem(RuntimeLogLevel.Error, "KillSwitch", "Kill switch tripped.", new { reason });
        return result;
    }

    public void ResetKillSwitch()
    {
        EnsureWired();
        _killSwitch?.Reset();
    }

    public void PublishTestAlert()
    {
        EnsureWired();
        _dispatcher?.Publish(
            AlertSeverity.Warning,
            "OwlTrader test alert",
            "This is a test notification from OwlTrader alert settings.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_dispatcher is not null)
        {
            await _dispatcher.DisposeAsync().ConfigureAwait(false);
        }
    }
}