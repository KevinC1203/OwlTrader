namespace QuantTrading.Domain;

/// <summary>
/// Broker-neutral calendar spread contract representation enforcing strict near-before-far expiry ordering (REQ-014).
/// </summary>
public sealed record CalendarSpreadSymbol(
    InstrumentId SpreadId,
    string ProductRoot,
    InstrumentId NearLeg,
    string NearExpiryYyyyMm,
    InstrumentId FarLeg,
    string FarExpiryYyyyMm)
{
    public static bool TryParse(
        InstrumentId spreadId,
        out CalendarSpreadSymbol? parsed,
        out string error)
    {
        parsed = null;
        var raw = spreadId.Value.Trim();
        var slashIndex = raw.IndexOf('/', StringComparison.Ordinal);
        if (slashIndex <= 0 || slashIndex != raw.LastIndexOf('/'))
        {
            error = $"Calendar spread symbol '{raw}' must be formatted as '<ROOT><YYYYMM>/<YYYYMM>'.";
            return false;
        }

        var left = raw[..slashIndex].Trim();
        var right = raw[(slashIndex + 1)..].Trim();
        if (left.Length == 0 || right.Length == 0)
        {
            error = $"Calendar spread symbol '{raw}' must specify both near and far legs.";
            return false;
        }

        if (!TryExtractLegComponentsInternal(left, out var productRoot, out var nearExpiry))
        {
            error = $"Calendar spread near leg '{left}' must end with a valid 6-digit YYYYMM expiry.";
            return false;
        }

        string farExpiry;
        InstrumentId farLeg;
        if (IsValidExpiryYyyyMm(right.AsSpan()))
        {
            farExpiry = right;
            var nearPrefix = left[..^6];
            farLeg = new InstrumentId($"{nearPrefix}{farExpiry}");
        }
        else if (TryExtractLegComponentsInternal(right, out var farRoot, out farExpiry))
        {
            if (!string.Equals(productRoot, farRoot, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Calendar spread legs must share the same product root ('{productRoot}' vs '{farRoot}').";
                return false;
            }

            farLeg = new InstrumentId(right);
        }
        else
        {
            error = $"Calendar spread far leg '{right}' must be a valid 6-digit YYYYMM expiry or matching leg symbol.";
            return false;
        }

        if (string.CompareOrdinal(nearExpiry, farExpiry) >= 0)
        {
            error = $"Calendar spread near expiry '{nearExpiry}' must strictly precede far expiry '{farExpiry}'.";
            return false;
        }

        parsed = new CalendarSpreadSymbol(
            spreadId,
            productRoot,
            new InstrumentId(left),
            nearExpiry,
            farLeg,
            farExpiry);
        error = string.Empty;
        return true;
    }

    public static CalendarSpreadSymbol CreateValidated(
        InstrumentId spreadId,
        InstrumentId nearLeg,
        string nearExpiryYyyyMm,
        InstrumentId farLeg,
        string farExpiryYyyyMm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nearExpiryYyyyMm);
        ArgumentException.ThrowIfNullOrWhiteSpace(farExpiryYyyyMm);

        var nearExpiry = nearExpiryYyyyMm.Trim();
        var farExpiry = farExpiryYyyyMm.Trim();
        if (!IsValidExpiryYyyyMm(nearExpiry.AsSpan()))
        {
            throw new ArgumentException($"Invalid near expiry '{nearExpiryYyyyMm}'; expected YYYYMM.", nameof(nearExpiryYyyyMm));
        }

        if (!IsValidExpiryYyyyMm(farExpiry.AsSpan()))
        {
            throw new ArgumentException($"Invalid far expiry '{farExpiryYyyyMm}'; expected YYYYMM.", nameof(farExpiryYyyyMm));
        }

        if (string.CompareOrdinal(nearExpiry, farExpiry) >= 0)
        {
            throw new ArgumentException(
                $"Calendar spread near expiry '{nearExpiry}' must strictly precede far expiry '{farExpiry}'.",
                nameof(nearExpiryYyyyMm));
        }

        string productRoot;
        if (TryExtractLegComponents(nearLeg, out var nearRoot, out _))
        {
            if (TryExtractLegComponents(farLeg, out var farRoot, out _)
                && !string.Equals(nearRoot, farRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"Calendar spread legs must share the same product root ('{nearRoot}' vs '{farRoot}').",
                    nameof(farLeg));
            }

            productRoot = nearRoot;
        }
        else if (TryParse(spreadId, out var parsedSpread, out _))
        {
            productRoot = parsedSpread!.ProductRoot;
        }
        else
        {
            var trimmed = nearLeg.Value.Trim();
            var dash = trimmed.IndexOf('-', StringComparison.Ordinal);
            productRoot = (dash > 0 ? trimmed[..dash] : trimmed).ToUpperInvariant();
        }

        return new CalendarSpreadSymbol(spreadId, productRoot, nearLeg, nearExpiry, farLeg, farExpiry);
    }

    public static bool TryExtractLegComponents(
        InstrumentId legId,
        out string productRoot,
        out string expiryYyyyMm)
    {
        return TryExtractLegComponentsInternal(legId.Value.Trim(), out productRoot, out expiryYyyyMm);
    }

    public static bool TryValidateLegOrder(
        InstrumentId leg1,
        InstrumentId leg2,
        out CalendarSpreadSymbol? spread,
        out string error)
    {
        spread = null;
        if (leg1.Value.Contains('/', StringComparison.Ordinal))
        {
            if (!TryParse(leg1, out var parsedSpread, out error))
            {
                return false;
            }

            if (!TryExtractLegComponents(leg2, out var leg2Root, out var leg2Expiry))
            {
                error = $"Calendar spread second leg '{leg2.Value}' must end with a valid 6-digit YYYYMM expiry.";
                return false;
            }

            if (!string.Equals(parsedSpread!.ProductRoot, leg2Root, StringComparison.OrdinalIgnoreCase))
            {
                error = $"Calendar spread legs must share the same product root ('{parsedSpread.ProductRoot}' vs '{leg2Root}').";
                return false;
            }

            if (string.CompareOrdinal(parsedSpread.NearExpiryYyyyMm, leg2Expiry) >= 0)
            {
                error = $"Calendar spread near expiry '{parsedSpread.NearExpiryYyyyMm}' must strictly precede far expiry '{leg2Expiry}'.";
                return false;
            }

            if (!string.Equals(parsedSpread.FarExpiryYyyyMm, leg2Expiry, StringComparison.Ordinal))
            {
                error = $"Calendar spread second leg expiry '{leg2Expiry}' does not match spread far expiry '{parsedSpread.FarExpiryYyyyMm}'.";
                return false;
            }

            spread = parsedSpread;
            error = string.Empty;
            return true;
        }

        if (!TryExtractLegComponents(leg1, out var root1, out var expiry1))
        {
            error = $"Calendar spread leg 1 '{leg1.Value}' must end with a valid 6-digit YYYYMM expiry.";
            return false;
        }

        if (!TryExtractLegComponents(leg2, out var root2, out var expiry2))
        {
            error = $"Calendar spread leg 2 '{leg2.Value}' must end with a valid 6-digit YYYYMM expiry.";
            return false;
        }

        if (!string.Equals(root1, root2, StringComparison.OrdinalIgnoreCase))
        {
            error = $"Calendar spread legs must share the same product root ('{root1}' vs '{root2}').";
            return false;
        }

        if (string.CompareOrdinal(expiry1, expiry2) >= 0)
        {
            error = $"Calendar spread near expiry '{expiry1}' must strictly precede far expiry '{expiry2}'.";
            return false;
        }

        spread = new CalendarSpreadSymbol(
            new InstrumentId($"{leg1.Value.Trim()}/{expiry2}"),
            root1,
            leg1,
            expiry1,
            leg2,
            expiry2);
        error = string.Empty;
        return true;
    }

    public static bool IsValidExpiryYyyyMm(ReadOnlySpan<char> value)
    {
        if (value.Length != 6)
        {
            return false;
        }

        for (var i = 0; i < 6; i++)
        {
            if (!char.IsAsciiDigit(value[i]))
            {
                return false;
            }
        }

        var year = ((value[0] - '0') * 1000)
            + ((value[1] - '0') * 100)
            + ((value[2] - '0') * 10)
            + (value[3] - '0');
        var month = ((value[4] - '0') * 10) + (value[5] - '0');
        return year is >= 1900 and <= 9999 && month is >= 1 and <= 12;
    }

    private static bool TryExtractLegComponentsInternal(
        string value,
        out string productRoot,
        out string expiryYyyyMm)
    {
        productRoot = string.Empty;
        expiryYyyyMm = string.Empty;

        if (value.Length <= 6)
        {
            return false;
        }

        var expirySpan = value.AsSpan(value.Length - 6, 6);
        if (!IsValidExpiryYyyyMm(expirySpan))
        {
            return false;
        }

        var prefixSpan = value.AsSpan(0, value.Length - 6);
        if (!prefixSpan.IsEmpty && prefixSpan[^1] == '-')
        {
            prefixSpan = prefixSpan[..^1];
        }

        if (!IsValidProductRoot(prefixSpan))
        {
            return false;
        }

        productRoot = prefixSpan.ToString().ToUpperInvariant();
        expiryYyyyMm = expirySpan.ToString();
        return true;
    }

    private static bool IsValidProductRoot(ReadOnlySpan<char> root)
    {
        if (root.IsEmpty)
        {
            return false;
        }

        var hasLetter = false;
        foreach (var ch in root)
        {
            if (char.IsAsciiLetter(ch))
            {
                hasLetter = true;
            }
            else if (!char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return hasLetter;
    }
}
