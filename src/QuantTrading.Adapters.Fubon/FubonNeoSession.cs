namespace QuantTrading.Adapters.Fubon;

using FubonNeo.Sdk;
using FugleMarketData.WebsocketClient;
using FugleMarketData.WebsocketModels;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

public sealed class FubonNeoSession : IDisposable
{
    private readonly FubonNeoConnectionOptions _options;
    private readonly object _gate = new();
    private FubonSDK? _sdk;
    private IReadOnlyList<Account> _discoveredAccounts = [];
    private readonly Dictionary<FubonNeoAccountKey, Account> _accountsByKey = new();
    private bool _realtimeInitialized;

    public FubonNeoSession(FubonNeoConnectionOptions options)
    {
        _options = options;
        options.ValidateCredentialsOrThrow();
    }

    public IReadOnlyList<Account> DiscoveredAccounts
    {
        get
        {
            lock (_gate)
            {
                return _discoveredAccounts;
            }
        }
    }

    public FubonSDK Sdk => _sdk ?? throw new InvalidOperationException("Fubon session is not connected.");

    /// <summary>Governance gate for live calendar spread orders (ADR-009 / REQ-014; default false).</summary>
    public bool EnableLiveCalendarSpreadOrders => _options.EnableLiveCalendarSpreadOrders;

    /// <summary>Legacy single-account accessor; use <see cref="ResolveSdkAccount"/> for routed trading.</summary>
    public Account Account => ResolveSdkAccountFallback();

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

            ApplyDiscoveredAccounts(FubonNeoLoginAccounts.ExtractAccounts(login));
        }
    }

    public Account ResolveSdkAccount(AccountId accountId, IAccountBindingCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!catalog.TryResolve(accountId, out var binding))
        {
            throw new InvalidOperationException($"Unknown account '{accountId.Value}'.");
        }

        return ResolveSdkAccount(binding);
    }

    public Account ResolveSdkAccount(TradingAccountBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        lock (_gate)
        {
            EnsureConnectedLocked();
            if (FubonNeoAccountKey.TryFromBinding(binding) is { } key && _accountsByKey.TryGetValue(key, out var match))
            {
                return match;
            }

            throw new InvalidOperationException(
                $"Fubon account '{binding.AccountId.Value}' is not bound to a discovered Neo account (branch/account/type).");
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

    /// <summary>
    /// Initializes a new realtime market-data client set and returns its futures/options WebSocket client.
    /// Callers MUST retain references to previously returned clients and disconnect them on shutdown so
    /// no orphaned connections consume the 7-connection quota.
    /// </summary>
    public FugleWebsocketFutOptClient CreateFutOptWebSocketClient()
    {
        lock (_gate)
        {
            if (_sdk is null)
            {
                throw new InvalidOperationException("Fubon session is not connected.");
            }

            var baseUrl = NormalizeRealtimeWebSocketBaseUrl(_options.RealtimeWebSocketBaseUrl);
            _sdk.InitRealtime(Mode.Normal, new WebsocketVersionOptions(), baseUrl);
            _realtimeInitialized = true;
            return _sdk.MarketData?.WebSocketClient?.FutureOption
                ?? throw new InvalidOperationException("Fubon market data WebSocket is unavailable after login.");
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
            _discoveredAccounts = [];
            _accountsByKey.Clear();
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

    internal void ApplyDiscoveredAccountsForTests(IReadOnlyList<Account> accounts)
    {
        lock (_gate)
        {
            ApplyDiscoveredAccounts(accounts);
        }
    }

    private void ApplyDiscoveredAccounts(IReadOnlyList<Account> accounts)
    {
        _discoveredAccounts = accounts;
        _accountsByKey.Clear();
        foreach (var account in accounts)
        {
            _accountsByKey[FubonNeoAccountKey.FromSdkAccount(account)] = account;
        }
    }

    private Account ResolveSdkAccountFallback()
    {
        lock (_gate)
        {
            EnsureConnectedLocked();
            if (TryResolveLegacyOptionsLocked() is { } legacy)
            {
                return legacy;
            }

            if (_discoveredAccounts.Count == 1)
            {
                return _discoveredAccounts[0];
            }

            if (_discoveredAccounts.Count > 1)
            {
                throw new InvalidOperationException(
                    "Multiple Fubon accounts are available; resolve by core AccountId instead of using the default Account.");
            }

            throw new InvalidOperationException("Fubon login returned no accounts.");
        }
    }

    private Account? TryResolveLegacyOptionsLocked()
    {
        if (string.IsNullOrWhiteSpace(_options.BranchNo)
            || string.IsNullOrWhiteSpace(_options.AccountNumber)
            || string.IsNullOrWhiteSpace(_options.AccountType))
        {
            return null;
        }

        var key = FubonNeoAccountKey.FromPayload(
            _options.BranchNo,
            _options.AccountNumber,
            _options.AccountType);
        if (_accountsByKey.TryGetValue(key, out var found))
        {
            return found;
        }

        return null;
    }

    private void EnsureConnectedLocked()
    {
        if (_sdk is null && _discoveredAccounts.Count == 0)
        {
            throw new InvalidOperationException("Fubon session is not connected.");
        }
    }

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