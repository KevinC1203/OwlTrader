namespace QuantTrading.Risk.Alerts;

public interface IAlertNotifier
{
    string Channel { get; }

    bool IsConfigured { get; }

    Task NotifyAsync(AlertMessage message, CancellationToken cancellationToken);
}