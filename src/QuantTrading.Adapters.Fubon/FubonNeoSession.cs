namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using FugleMarketData.WebsocketClient;
using FugleMarketData.WebsocketModels;

public sealed class FubonNeoSession : IDisposable
{
    private readonly FubonNeoConnectionOptions _options;
    private readonly object _gate = new();
    private FubonSDK? _sdk;
    private Account? _account;
    private bool _realtimeInitialized;

    public FubonNeoSession(FubonNeoConnectionOptions options)
    {
        _options = options;
        options.ValidateOrThrow();
    }

    public Account Account => _account ?? throw new InvalidOperationException("Fubon session is not connected.");

    public FubonSDK Sdk => _sdk ?? throw new InvalidOperationException("Fubon session is not connected.");

    public void Connect()
    {
        lock (_gate)
        {
            if (_sdk is not null)
            {
                return;
            }

            _sdk = new FubonSDK();
            var login = Login(_sdk, _options);
            if (!login.isSuccess)
            {
                throw new InvalidOperationException($"Fubon login failed: {login.message}");
            }

            _account = new Account(
                _options.AccountName,
                _options.BranchNo,
                _options.AccountNumber,
                _options.AccountType);
        }
    }

    public void EnsureRealtime()
    {
        lock (_gate)
        {
            if (_realtimeInitialized || _sdk is null)
            {
                return;
            }

            _sdk.InitRealtime(Mode.Normal, new WebsocketVersionOptions(), string.Empty);
            _realtimeInitialized = true;
        }
    }

    public void WireTradingCallbacks(
        Action<FutOptOrderResult> onOrder,
        Action<FutOptOrderResult> onOrderChanged,
        Action<FutOptFilledData> onFilled,
        Action<string, string> onEvent)
    {
        var sdk = Sdk;
        sdk.OnFutoptOrder += (_, result) => onOrder(result);
        sdk.OnFutoptOrderChanged += (_, result) => onOrderChanged(result);
        sdk.OnFutoptFilled += (_, fill) => onFilled(fill);
        sdk.OnEvent += onEvent;
    }

    public void Disconnect()
    {
        lock (_gate)
        {
            if (_sdk is null)
            {
                return;
            }

            _sdk.Logout();
            _sdk.Dispose();
            _sdk = null;
            _account = null;
            _realtimeInitialized = false;
        }
    }

    public void Dispose() => Disconnect();

    private static LoginResponse Login(FubonSDK sdk, FubonNeoConnectionOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            return sdk.ApikeyLogin(
                options.ApiKey!,
                options.ApiSecret!,
                options.ApiAccountId!,
                options.UserId ?? string.Empty);
        }

        return sdk.Login(
            options.UserId!,
            options.Password!,
            options.CertPath!,
            options.CertPassword!);
    }
}