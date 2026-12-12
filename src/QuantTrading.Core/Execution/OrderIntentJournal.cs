namespace QuantTrading.Core.Execution;

using System.Text.Json;
using QuantTrading.Abstractions;
using QuantTrading.Domain;

internal static class OrderIntentJournal
{
    public static async Task<bool> TryAppendSubmitIntentAsync(
        ITradingEventJournal journal,
        Order order,
        long recordedAtNs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(order);

        var payload = JsonSerializer.Serialize(new
        {
            orderId = order.OrderId.Value,
            clientOrderId = order.ClientOrderId.Value,
            instrumentId = order.InstrumentId.Value,
            side = order.Side.ToString(),
            orderType = order.OrderType.ToString(),
            timeInForce = order.TimeInForce.ToString(),
            quantity = order.OriginalQuantity.Value,
            limitPrice = order.LimitPrice?.Value,
        });

        await journal.AppendAsync(
            new TradingJournalRecord(0, recordedAtNs, "OrderSubmitIntent", payload, SchemaVersion: 1),
            cancellationToken).ConfigureAwait(false);
        return true;
    }
}