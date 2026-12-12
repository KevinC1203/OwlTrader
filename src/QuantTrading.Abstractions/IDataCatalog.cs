using QuantTrading.Domain;

namespace QuantTrading.Abstractions;

public interface IDataCatalog
{
    Task<IReadOnlyList<Instrument>> GetInstrumentsAsync(
        InstrumentQuery query,
        CancellationToken cancellationToken);

    Task ImportBarsAsync(BarImportRequest request, CancellationToken cancellationToken);

    Task<CatalogImportResult> ImportFromProfileAsync(
        CatalogImportRequest request,
        CancellationToken cancellationToken);

    IAsyncEnumerable<Bar> ReadBarsAsync(BarQuery query, CancellationToken cancellationToken);

    IAsyncEnumerable<TradeTick> ReadTradesAsync(TradeQuery query, CancellationToken cancellationToken);
}