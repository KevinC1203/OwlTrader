namespace QuantTrading.Charts.Settings;

public sealed class DesktopHostServices
{
    public required DesktopSettingsService Settings { get; init; }

    public required DesktopRuntimeService Runtime { get; init; }

    public required IDesktopSecretStore Secrets { get; init; }

    public required INativeFileDialog FileDialog { get; init; }
}
