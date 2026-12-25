namespace QuantTrading.Cache;

using QuantTrading.Domain;

/// <summary>In-memory authoritative views; mutate only on the Trading Core thread.</summary>
public sealed class TradingCache
{
    private readonly Dictionary<OrderId, Order> _orders = new();
    private readonly Dictionary<(AccountId AccountId, InstrumentId InstrumentId), Position> _positions = new();
    private readonly Dictionary<AccountId, AccountSnapshot> _accounts = new();
    private readonly List<(AccountId AccountId, Fill Fill)> _fills = [];

    public void UpsertOrder(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);
        OrderQuantityInvariant.Validate(order);
        _orders[order.OrderId] = order;
    }

    public Order? GetOrder(OrderId orderId) =>
        _orders.TryGetValue(orderId, out var order) ? order : null;

    public IReadOnlyList<Order> GetOpenOrders() =>
        _orders.Values
            .Where(o => o.Status is not OrderStatus.Filled
                and not OrderStatus.Canceled
                and not OrderStatus.Rejected
                and not OrderStatus.Denied
                and not OrderStatus.Expired)
            .ToList();

    public IReadOnlyList<Order> GetAllOrders() => [.. _orders.Values];

    public void RecordFill(AccountId accountId, Fill fill)
    {
        ArgumentNullException.ThrowIfNull(fill);
        _fills.Add((accountId, fill));
    }

    public IReadOnlyList<Fill> GetFills(AccountId accountId) =>
        _fills.Where(f => f.AccountId == accountId).Select(f => f.Fill).ToList();

    public void UpsertPosition(Position position)
    {
        ArgumentNullException.ThrowIfNull(position);
        _positions[(position.AccountId, position.InstrumentId)] = position;
    }

    public Position? GetPosition(AccountId accountId, InstrumentId instrumentId) =>
        _positions.TryGetValue((accountId, instrumentId), out var position) ? position : null;

    public IReadOnlyList<Position> GetPositions(AccountId accountId) =>
        _positions.Values.Where(p => p.AccountId == accountId).ToList();

    public IReadOnlyList<Position> GetAllPositions() => [.. _positions.Values];

    public void SetAccount(AccountSnapshot account)
    {
        ArgumentNullException.ThrowIfNull(account);
        _accounts[account.AccountId] = account;
    }

    public AccountSnapshot? GetAccount(AccountId accountId) =>
        _accounts.TryGetValue(accountId, out var snapshot) ? snapshot : null;

    public IReadOnlyList<AccountSnapshot> GetAllAccounts() => _accounts.Values.ToList();
}