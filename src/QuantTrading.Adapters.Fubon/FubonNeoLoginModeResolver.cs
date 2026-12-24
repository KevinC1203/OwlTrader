namespace QuantTrading.Adapters.Fubon;

/// <summary>Resolves and validates the active Fubon login mode.</summary>
public static class FubonNeoLoginModeResolver
{
    public static FubonNeoLoginMode Resolve(FubonNeoConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.LoginMode is { } explicitMode)
        {
            return explicitMode;
        }

        if (!string.IsNullOrWhiteSpace(options.ApiKey) && string.IsNullOrWhiteSpace(options.Password))
        {
            return FubonNeoLoginMode.ApiKey;
        }

        return FubonNeoLoginMode.Password;
    }

    public static FubonNeoLoginMode Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return FubonNeoLoginMode.Password;
        }

        return raw.Trim() switch
        {
            "apiKey" or "apikey" or "API_KEY" or "APIKEY" => FubonNeoLoginMode.ApiKey,
            "password" or "certificate" or "cert" or "PASSWORD" => FubonNeoLoginMode.Password,
            _ => throw new InvalidOperationException($"Unknown Fubon login mode '{raw}'."),
        };
    }
}