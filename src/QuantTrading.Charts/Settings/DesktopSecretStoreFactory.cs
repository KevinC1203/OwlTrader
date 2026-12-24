namespace QuantTrading.Charts.Settings;

public static class DesktopSecretStoreFactory
{
    public static IDesktopSecretStore CreateDefault()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsCredentialSecretStore();
        }

        return new MemoryDesktopSecretStore();
    }
}
