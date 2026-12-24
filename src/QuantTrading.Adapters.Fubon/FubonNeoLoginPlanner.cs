namespace QuantTrading.Adapters.Fubon;

/// <summary>Maps <see cref="FubonNeoConnectionOptions"/> to FubonNeo SDK 2.5.0 login parameters.</summary>
public static class FubonNeoLoginPlanner
{
    public sealed record LoginArguments(
        bool UseApiKey,
        string PersonalId,
        string Second,
        string CertPath,
        string? CertPass);

    public static LoginArguments Plan(FubonNeoConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.ValidateOrThrow();

        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            var userId = options.UserId!;
            return new LoginArguments(
                UseApiKey: true,
                PersonalId: userId,
                Second: options.ApiKey!,
                CertPath: options.CertPath!,
                CertPass: string.IsNullOrWhiteSpace(options.CertPassword) ? userId : options.CertPassword);
        }

        return new LoginArguments(
            UseApiKey: false,
            PersonalId: options.UserId!,
            Second: options.Password!,
            CertPath: options.CertPath!,
            CertPass: options.CertPassword);
    }
}