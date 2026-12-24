namespace QuantTrading.Adapters.Fubon;

/// <summary>Surfaces Fubon SDK <c>isSuccess=false</c> responses instead of treating them as empty data.</summary>
public static class FubonNeoResponseGuard
{
    public static void EnsureSuccess(bool isSuccess, string? message, string operation)
    {
        if (isSuccess)
        {
            return;
        }

        var detail = string.IsNullOrWhiteSpace(message) ? "no message" : message.Trim();
        throw new InvalidOperationException($"Fubon {operation} failed: {detail}");
    }
}