namespace QuantTrading.Adapters.Fubon;

/// <summary>Maps <see cref="FubonNeoConnectionOptions"/> to FubonNeo SDK 2.5.0 login parameters.</summary>
public static class FubonNeoLoginPlanner
{
    public sealed record LoginArguments(
        FubonNeoLoginMode Mode,
        string PersonalId,
        string Second,
        string CertPath,
        string CertPass);

    public static LoginArguments Plan(FubonNeoConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ValidateOrThrow();
        var mode = FubonNeoLoginModeResolver.Resolve(options);
        return mode switch
        {
            FubonNeoLoginMode.ApiKey => new LoginArguments(
                mode,
                options.UserId!,
                options.ApiKey!,
                options.CertPath!,
                options.CertPassword!),
            FubonNeoLoginMode.Password => new LoginArguments(
                mode,
                options.UserId!,
                options.Password!,
                options.CertPath!,
                options.CertPassword!),
            _ => throw new InvalidOperationException($"Unsupported Fubon login mode '{mode}'."),
        };
    }
}