namespace QuantTrading.DataCatalog;

using System.Globalization;
using QuantTrading.Domain;

public static class GoldenTickCsvReader
{
    public static IReadOnlyList<TradeTick> ReadFile(string path)
    {
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2)
        {
            return Array.Empty<TradeTick>();
        }

        var ticks = new List<TradeTick>();
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var parts = line.Split(',');
            var instrumentRaw = parts[0].Replace(":", "-", StringComparison.Ordinal);
            var price = decimal.Parse(parts[1], CultureInfo.InvariantCulture);
            var qty = decimal.Parse(parts[2], CultureInfo.InvariantCulture);
            var eventUtc = DateTimeOffset.Parse(parts[3], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
            var eventNs = eventUtc.ToUnixTimeMilliseconds() * 1_000_000L;

            ticks.Add(new TradeTick
            {
                InstrumentId = new InstrumentId(instrumentRaw),
                Price = new Price(price),
                Quantity = new Quantity(qty),
                EventTimestamp = new UtcNanoseconds(eventNs),
                ReceiveTimestamp = new UtcNanoseconds(eventNs + 1),
            });
        }

        return ticks;
    }
}