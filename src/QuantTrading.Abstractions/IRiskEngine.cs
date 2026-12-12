using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IRiskEngine
{
    RiskCheckResult ValidateOrder(OrderRequest request);

    void OnOrderEvent(OrderEvent orderEvent);

    void OnPositionEvent(PositionEvent positionEvent);

    void OnAccountUpdate(AccountSnapshot account);

    void EnableTrading();

    void DisableTrading(string reason);
}