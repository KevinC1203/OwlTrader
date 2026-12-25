namespace QuantTrading.Domain;

/// <summary>REQ-002: broker userDef must be ≤10 alphanumeric ASCII characters.</summary>
public static class CompactClientOrderIdGenerator
{
    private static int _counter;

    public static ClientOrderId Next(char prefix)
    {
        if (!char.IsAsciiLetterOrDigit(prefix))
        {
            throw new ArgumentException("Prefix must be alphanumeric ASCII.", nameof(prefix));
        }

        var seq = (uint)Interlocked.Increment(ref _counter);
        var suffix = ToBase36(seq);
        var value = $"{char.ToUpperInvariant(prefix)}{suffix}";
        if (value.Length > 10)
        {
            value = value[..10];
        }

        return new ClientOrderId(value);
    }

    private static string ToBase36(uint value)
    {
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        if (value == 0)
        {
            return "0";
        }

        Span<char> buffer = stackalloc char[16];
        var pos = buffer.Length;
        while (value > 0)
        {
            buffer[--pos] = alphabet[(int)(value % 36)];
            value /= 36;
        }

        return new string(buffer[pos..]);
    }
}