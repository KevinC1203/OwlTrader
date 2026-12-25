namespace QuantTrading.Risk.Tests;

using QuantTrading.Risk.Alerts;

public sealed class AlertDispatcherTests
{
    [Fact]
    public async Task REQ_Wave2_AC05_AlertDispatcher_RoutesBySeverity()
    {
        var notifier = new RecordingNotifier("test", configured: true);
        await using var dispatcher = new AlertDispatcher([notifier], AlertSeverity.Warning);
        dispatcher.Publish(AlertSeverity.Info, "info", "ignored");
        Assert.Empty(notifier.Messages);
        dispatcher.Publish(AlertSeverity.Critical, "crit", "body");
        await Task.Delay(100);
        Assert.Single(notifier.Messages);
    }

    [Fact]
    public async Task REQ_Wave2_AC06_AlertDispatcher_IsolatesNotifierFailure()
    {
        var failing = new ThrowingNotifier();
        var ok = new RecordingNotifier("ok", configured: true);
        await using var dispatcher = new AlertDispatcher([failing, ok], AlertSeverity.Info);
        await dispatcher.PublishAndWaitForTestsAsync(
            new AlertMessage(AlertSeverity.Info, "t", "b", DateTimeOffset.UtcNow),
            CancellationToken.None);
        Assert.Single(ok.Messages);
    }

    private sealed class RecordingNotifier(string channel, bool configured) : IAlertNotifier
    {
        public List<AlertMessage> Messages { get; } = [];

        public string Channel => channel;

        public bool IsConfigured => configured;

        public Task NotifyAsync(AlertMessage message, CancellationToken cancellationToken)
        {
            Messages.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingNotifier : IAlertNotifier
    {
        public string Channel => "fail";

        public bool IsConfigured => true;

        public Task NotifyAsync(AlertMessage message, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }
}