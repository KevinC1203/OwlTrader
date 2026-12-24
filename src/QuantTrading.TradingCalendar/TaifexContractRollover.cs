namespace QuantTrading.TradingCalendar;

using System.Text.Json;

public sealed class TaifexContractRollover
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly TaifexHolidayCalendar _holidays;
    private readonly Dictionary<string, int> _tradingDaysBeforeExpiryByProduct;
    private readonly List<ContractEntry> _contracts;

    private TaifexContractRollover(
        TaifexHolidayCalendar holidays,
        Dictionary<string, int> tradingDaysBeforeExpiryByProduct,
        List<ContractEntry> contracts)
    {
        _holidays = holidays;
        _tradingDaysBeforeExpiryByProduct = tradingDaysBeforeExpiryByProduct;
        _contracts = contracts;
    }

    public static TaifexContractRollover Load(string instrumentsPath, TaifexHolidayCalendar holidays)
    {
        var json = File.ReadAllText(instrumentsPath);
        var root = JsonSerializer.Deserialize<InstrumentsRoot>(json, JsonOptions)
            ?? throw new InvalidDataException($"Invalid instruments file: {instrumentsPath}");

        var rollN = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var product in root.Products ?? [])
        {
            if (string.IsNullOrWhiteSpace(product.ProductCode))
            {
                continue;
            }

            var n = product.RolloverRule?.TradingDaysBeforeExpiry ?? 2;
            rollN[product.ProductCode] = n;
        }

        var contracts = new List<ContractEntry>();
        foreach (var row in root.ContractCalendar ?? [])
        {
            if (string.IsNullOrWhiteSpace(row.Expiry)
                || !DateOnly.TryParse(row.LastTradingDay, out var lastDay))
            {
                continue;
            }

            contracts.Add(new ContractEntry(row.Expiry, lastDay));
        }

        contracts.Sort((a, b) => string.CompareOrdinal(a.Expiry, b.Expiry));
        return new TaifexContractRollover(holidays, rollN, contracts);
    }

    public DateOnly GetLastTradingDay(string productCode, string expiry)
    {
        var entry = ResolveContract(expiry)
            ?? throw new InvalidOperationException($"No contract calendar entry for expiry {expiry}.");
        _ = productCode;
        return entry.LastTradingDay;
    }

    public bool IsPastLastTradingDay(string productCode, string expiry, DateOnly tradingDay) =>
        tradingDay > GetLastTradingDay(productCode, expiry);

    public DateOnly GetRollTriggerDay(string productCode, string expiry, int? tradingDaysBeforeExpiryOverride = null)
    {
        var entry = ResolveContract(expiry)
            ?? throw new InvalidOperationException($"No contract calendar entry for expiry {expiry}.");
        var n = tradingDaysBeforeExpiryOverride
            ?? _tradingDaysBeforeExpiryByProduct.GetValueOrDefault(productCode, 2);
        return SubtractTradingDays(entry.LastTradingDay, n);
    }

    public bool ShouldRollOff(string productCode, string expiry, DateOnly tradingDay, int? tradingDaysBeforeExpiryOverride = null) =>
        tradingDay >= GetRollTriggerDay(productCode, expiry, tradingDaysBeforeExpiryOverride);

    public string? SelectFrontMonthExpiry(string productCode, DateOnly tradingDay, int? tradingDaysBeforeExpiryOverride = null)
    {
        foreach (var contract in _contracts)
        {
            if (tradingDay > contract.LastTradingDay)
            {
                continue;
            }

            if (tradingDay >= GetRollTriggerDay(productCode, contract.Expiry, tradingDaysBeforeExpiryOverride))
            {
                continue;
            }

            return contract.Expiry;
        }

        return null;
    }

    private ContractEntry? ResolveContract(string expiry) =>
        _contracts.FirstOrDefault(c => c.Expiry.Equals(expiry, StringComparison.OrdinalIgnoreCase));

    private DateOnly SubtractTradingDays(DateOnly from, int tradingDayCount)
    {
        var cursor = from;
        for (var i = 0; i < tradingDayCount; i++)
        {
            cursor = GetPreviousTradingDay(cursor);
        }

        return cursor;
    }

    private DateOnly GetPreviousTradingDay(DateOnly from)
    {
        var cursor = from.AddDays(-1);
        while (!_holidays.IsTradingDay(cursor))
        {
            cursor = cursor.AddDays(-1);
        }

        return cursor;
    }

    private sealed record ContractEntry(string Expiry, DateOnly LastTradingDay);

    private sealed class InstrumentsRoot
    {
        public List<ContractRow>? ContractCalendar { get; init; }

        public List<ProductRow>? Products { get; init; }
    }

    private sealed class ContractRow
    {
        public string? Expiry { get; init; }

        public string? LastTradingDay { get; init; }
    }

    private sealed class ProductRow
    {
        public string? ProductCode { get; init; }

        public RolloverRow? RolloverRule { get; init; }
    }

    private sealed class RolloverRow
    {
        public string? Kind { get; init; }

        public int TradingDaysBeforeExpiry { get; init; }
    }
}