namespace QuantTrading.DataCatalog;

using System.Text.Json;
using QuantTrading.Domain;

internal static class InstrumentsCatalogLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static async Task<IReadOnlyList<Instrument>> LoadAsync(
        string instrumentsConfigPath,
        InstrumentQuery query,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(instrumentsConfigPath);
        var doc = await JsonSerializer.DeserializeAsync<InstrumentsFile>(stream, JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (doc?.Products is null)
        {
            throw new InvalidDataException($"Invalid instruments config: {instrumentsConfigPath}");
        }

        var instruments = new List<Instrument>();
        foreach (var product in doc.Products)
        {
            if (string.IsNullOrWhiteSpace(product.ProductCode))
            {
                continue;
            }

            var tick = product.TickTable?.OrderBy(t => t.FromPrice).FirstOrDefault()?.Tick ?? 1m;
            var instrument = new Instrument
            {
                Id = new InstrumentId(product.ProductCode),
                Symbol = product.ProductCode,
                Venue = new VenueId(doc.Exchange ?? "TAIFEX"),
                AssetClass = AssetClass.Future,
                Currency = product.Currency ?? "TWD",
                PricePrecision = 0,
                QuantityPrecision = 0,
                TickSize = new Price(tick),
                ContractMultiplier = product.Multiplier ?? 1,
                MinimumOrderQuantity = new Quantity(1),
                TradingCalendarId = new TradingCalendarId(doc.Exchange ?? "TAIFEX"),
                IsTradable = product.Verified ?? false,
                ProductFamily = product.ProductCode,
            };

            if (query.Venue is not null && instrument.Venue != query.Venue)
            {
                continue;
            }

            if (query.AssetClass is not null && instrument.AssetClass != query.AssetClass)
            {
                continue;
            }

            if (query.IsTradable is not null && instrument.IsTradable != query.IsTradable)
            {
                continue;
            }

            instruments.Add(instrument);
        }

        return instruments;
    }

    private sealed class InstrumentsFile
    {
        public string? Exchange { get; init; }

        public List<ProductEntry>? Products { get; init; }
    }

    private sealed class ProductEntry
    {
        public string? ProductCode { get; init; }

        public bool? Verified { get; init; }

        public decimal? Multiplier { get; init; }

        public string? Currency { get; init; }

        public List<TickEntry>? TickTable { get; init; }
    }

    private sealed class TickEntry
    {
        public decimal FromPrice { get; init; }

        public decimal Tick { get; init; }
    }
}