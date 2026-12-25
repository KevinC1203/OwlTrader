namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;

public sealed class FubonNeoSdkSession : IFubonSdkSession
{
    private readonly FubonNeoSession _session;

    public FubonNeoSdkSession(FubonNeoSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
    }

    public Account Account => _session.Account;

    public FutOptFunctions FutOpt => _session.Sdk.FutOpt;

    public StockFunctions Stock => _session.Sdk.Stock;
}