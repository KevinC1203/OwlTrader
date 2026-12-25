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

            var baseUrl = NormalizeRealtimeWebSocketBaseUrl(_options.RealtimeWebSocketBaseUrl);
            _sdk.InitRealtime(Mode.Normal, new WebsocketVersionOptions(), baseUrl);
            _realtimeInitialized = true;
        }
    }

    public void WireTradingCallbacks(
        Action<FutOptOrderResult> onFutOptOrder,
        Action<FutOptOrderResult> onFutOptOrderChanged,
        Action<FutOptFilledData> onFutOptFilled,
        Action<string, string> onEvent,
        Action<OrderResult>? onStockOrder = null,
        Action<OrderResult>? onStockOrderChanged = null,
        Action<FilledData>? onStockFilled = null)
    {
        var sdk = Sdk;
        sdk.OnFutoptOrder += (_, result) => onFutOptOrder(result);
        sdk.OnFutoptOrderChanged += (_, result) => onFutOptOrderChanged(result);
        sdk.OnFutoptFilled += (_, fill) => onFutOptFilled(fill);
        if (onStockOrder is not null)
        {
            sdk.OnOrder += (_, result) => onStockOrder(result);
        }

        if (onStockOrderChanged is not null)
        {
            sdk.OnOrderChanged += (_, result) => onStockOrderChanged(result);
        }

        if (onStockFilled is not null)
        {
            sdk.OnFilled += (_, fill) => onStockFilled(fill);
        }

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

    public Task<bool> TryReconnectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            Disconnect();
            try
            {
                Connect();
                EnsureRealtime();
                return Task.FromResult(true);
            }
            catch
            {
                return Task.FromResult(false);
            }
        }
    }

    public void Dispose() => Disconnect();

    public static string? NormalizeRealtimeWebSocketBaseUrl(string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? null : configured.Trim();

    private static LoginResponse Login(FubonSDK sdk, FubonNeoConnectionOptions options)
    {
        var plan = FubonNeoLoginPlanner.Plan(options);
        return plan.Mode switch
        {
            FubonNeoLoginMode.ApiKey => sdk.ApikeyLogin(
                plan.PersonalId,
                plan.Second,
                plan.CertPath,
                plan.CertPass),
            FubonNeoLoginMode.Password => sdk.Login(
                plan.PersonalId,
                plan.Second,
                plan.CertPath,
                plan.CertPass),
            _ => throw new InvalidOperationException($"Unsupported Fubon login mode '{plan.Mode}'."),
        };
    }
}