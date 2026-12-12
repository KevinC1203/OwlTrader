namespace QuantTrading.DataCatalog;

using System.Globalization;
using QuantTrading.Domain;

public static class GoldenBarCsvReader
{
    public static IReadOnlyList<Bar> ReadFile(string csvPath)
    {
        var lines = File.ReadAllLines(csvPath);
        if (lines.Length < 2)
        {
            return [];
        }

        var bars = new List<Bar>();
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var parts = line.Split(',');
            if (parts.Length < 7)
            {
                continue;
            }

            var instrument = parts[0].Replace(":", "-", StringComparison.Ordinal);
            var startUtc = DateTime.Parse(parts[6], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
            var startNs = new UtcNanoseconds(new DateTimeOffset(startUtc).ToUnixTimeMilliseconds() * 1_000_000L);
            var endNs = new UtcNanoseconds(startNs.Value + 60_000_000_000L);

            bars.Add(new Bar
            {
                InstrumentId = new InstrumentId(instrument),
                BarType = new BarType("1m"),
                Open = new Price(decimal.Parse(parts[1], CultureInfo.InvariantCulture)),
                High = new Price(decimal.Parse(parts[2], CultureInfo.InvariantCulture)),
                Low = new Price(decimal.Parse(parts[3], CultureInfo.InvariantCulture)),
                Close = new Price(decimal.Parse(parts[4], CultureInfo.InvariantCulture)),
                Volume = new Quantity(decimal.Parse(parts[5], CultureInfo.InvariantCulture)),
                StartTimestamp = startNs,
                EndTimestamp = endNs,
                IsClosed = true,
                Source = "golden-csv",
            });
        }

        return bars;
    }
}