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
    private readonly object _listenerGate = new();
    private readonly List<Action<string>> _killSwitchListeners = [];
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

    public IDisposable AddKillSwitchListener(Action<string> listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        lock (_listenerGate)
        {
            _killSwitchListeners.Add(listener);
        }

        return new ListenerRegistration(() =>
        {
            lock (_listenerGate)
            {
                _killSwitchListeners.Remove(listener);
            }
        });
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
            NotifyKillSwitchListeners(reason);
            throw new InvalidOperationException("Trading runtime is not active.");
        }

        var result = _killSwitch.Trip(reason);
        _logs.LogSystem(RuntimeLogLevel.Error, "KillSwitch", "Kill switch tripped.", new { reason });
        NotifyKillSwitchListeners(reason);
        return result;
    }

    public void ResetKillSwitch()
    {
        EnsureWired();
        _killSwitch?.Reset();
    }

    private void NotifyKillSwitchListeners(string reason)
    {
        Action<string>[] snapshot;
        lock (_listenerGate)
        {
            snapshot = _killSwitchListeners.ToArray();
        }

        foreach (var listener in snapshot)
        {
            try
            {
                listener(reason);
            }
#pragma warning disable CA1031 // Kill switch listeners must be isolated so all listeners and core flatten execute.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _logs.LogSystem(RuntimeLogLevel.Error, "KillSwitch", $"Kill switch listener failed: {ex.Message}");
            }
        }
    }

    private sealed class ListenerRegistration(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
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