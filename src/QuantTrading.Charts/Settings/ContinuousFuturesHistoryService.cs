namespace QuantTrading.Charts.Settings;

using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Application;
using QuantTrading.Backtest.BarHistorical;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed record ContinuousBackfillSegmentResult(
    string ExpiryYyyyMm,
    string InstrumentId,
    bool Succeeded,
    string? Error,
    int RowsWritten,
    string? Session = null);

public sealed record ContinuousBackfillSummary(
    string ContinuousSymbol,
    int SegmentsRequested,
    int SegmentsSucceeded,
    int TotalRowsWritten,
    int? StitchedBarCount,
    IReadOnlyList<ContinuousBackfillSegmentResult> Segments,
    string? Error)
{
    public static ContinuousBackfillSummary Failed(string symbol, string error) =>
        new(symbol, 0, 0, 0, null, [], error);
}

public static class ContinuousFuturesHistoryService
{
    private static readonly TimeZoneInfo Taipei = TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei");

    public static async Task EnsureContinuousHistoryAsync(
        MarketDataCatalogApplicationService marketData,
        SymbolContinuousContractResolver resolver,
        SymbolDefinition symbol,
        string interval,
        long fromUtcSeconds,
        long toUtcSeconds,
        string session,
        CancellationToken cancellationToken,
        SymbolSettingsStore? symbolSettings = null)
    {
        if (!symbol.IsContinuous || symbol.ContinuousConfig is null)
        {
            return;
        }

        if (!marketData.IsQuoteSessionActive || string.IsNullOrWhiteSpace(session))
        {
            return;
        }

        var from = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(fromUtcSeconds), Taipei).DateTime);
        var to = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(toUtcSeconds), Taipei).DateTime);
        if (to < from)
        {
            return;
        }

        var kind = interval.Trim().ToLowerInvariant() is "1d" or "1w" ? "1d" : "1m";
        var request = new BackfillRequest
        {
            InstrumentId = symbol.Symbol,
            Kind = kind,
            FromTaipei = from.ToString("yyyy-MM-dd"),
            ToTaipei = to.ToString("yyyy-MM-dd"),
            Session = session,
        };
        _ = await BackfillContinuousAsync(marketData, resolver, symbol, request, cancellationToken, symbolSettings: symbolSettings)
            .ConfigureAwait(false);
    }

    public static async Task<ContinuousBackfillSummary> BackfillContinuousAsync(
        MarketDataCatalogApplicationService marketData,
        SymbolContinuousContractResolver resolver,
        SymbolDefinition symbol,
        BackfillRequest request,
        CancellationToken cancellationToken,
        IDataCatalog? stitchedBarCatalog = null,
        TaifexHolidayCalendar? holidays = null,
        SymbolSettingsStore? symbolSettings = null)
    {
        ArgumentNullException.ThrowIfNull(marketData);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(symbol);
        ArgumentNullException.ThrowIfNull(request);

        if (!symbol.IsContinuous || symbol.ContinuousConfig is null)
        {
            return ContinuousBackfillSummary.Failed(symbol.Symbol, "Symbol is not a continuous futures definition.");
        }

        if (string.IsNullOrWhiteSpace(request.FromTaipei)
            || string.IsNullOrWhiteSpace(request.ToTaipei)
            || string.IsNullOrWhiteSpace(request.Kind)
            || string.IsNullOrWhiteSpace(request.Session))
        {
            return ContinuousBackfillSummary.Failed(symbol.Symbol, "from, to, kind, and session are required.");
        }

        if (MarketDataBackfillSessions.IsAllSessions(request.Session))
        {
            return await BackfillContinuousAllSessionsAsync(
                marketData,
                resolver,
                symbol,
                request,
                cancellationToken,
                stitchedBarCatalog,
                holidays,
                symbolSettings).ConfigureAwait(false);
        }

        var rangeStart = TaipeiMidnightNs(DateOnly.Parse(request.FromTaipei));
        var rangeEnd = TaipeiMidnightNs(DateOnly.Parse(request.ToTaipei).AddDays(1));
        var segments = resolver.GetSegmentsCoveringRange(symbol, rangeStart, rangeEnd, request.Session);
        var results = new List<ContinuousBackfillSegmentResult>();
        var totalRows = 0;
        var succeeded = 0;

        foreach (var segment in segments)
        {
            var instrument = BuildFubonEntry(symbol, segment);
            var storageSlot = symbolSettings?.TryResolveBarStorageSlot(symbol.Symbol);
            var segmentRequest = new BackfillRequest
            {
                InstrumentId = instrument.InstrumentId,
                Kind = request.Kind,
                FromTaipei = ToTaipeiDate(segment.SegmentStartInclusive).ToString("yyyy-MM-dd"),
                ToTaipei = ToTaipeiDateInclusive(segment.SegmentEndExclusive).ToString("yyyy-MM-dd"),
                Session = request.Session,
                StorageSourceId = storageSlot?.StorageSourceId ?? request.StorageSourceId,
                StorageSymbolCode = segment.CanonicalSymbol,
            };

            try
            {
                var status = await marketData.BackfillOutrightInstrumentAsync(instrument, segmentRequest, cancellationToken)
                    .ConfigureAwait(false);
                succeeded++;
                totalRows += status.RowsWritten;
                results.Add(new ContinuousBackfillSegmentResult(
                    segment.ExpiryYyyyMm,
                    instrument.InstrumentId,
                    true,
                    null,
                    status.RowsWritten,
                    request.Session));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                results.Add(new ContinuousBackfillSegmentResult(
                    segment.ExpiryYyyyMm,
                    instrument.InstrumentId,
                    false,
                    ex.Message,
                    0,
                    request.Session));
            }
        }

        int? stitchedCount = null;
        if (stitchedBarCatalog is not null && succeeded > 0)
        {
            var loader = new BarHistoricalLoader(
                stitchedBarCatalog,
                holidays,
                _ => symbol,
                resolver,
                symbolSettings?.CreateCanonicalMapper(),
                symbolSettings is null
                    ? null
                    : (sym, asOf) => symbolSettings.TryResolveFrontMonthOutright(sym, asOf),
                symbolSettings is null ? null : symbolSettings.TryResolveBarStorageSlot);
            var bars = await loader.LoadAsync(
                new BarDataSeriesConfig(symbol.Symbol, request.Kind == "1d" ? "1d" : "1m", request.Session!),
                rangeStart,
                rangeEnd,
                null,
                cancellationToken).ConfigureAwait(false);
            stitchedCount = bars.Count;
        }

        return new ContinuousBackfillSummary(
            symbol.Symbol,
            segments.Count,
            succeeded,
            totalRows,
            stitchedCount,
            results,
            succeeded == 0 && segments.Count > 0 ? "No monthly contracts were downloaded." : null);
    }

    private static async Task<ContinuousBackfillSummary> BackfillContinuousAllSessionsAsync(
        MarketDataCatalogApplicationService marketData,
        SymbolContinuousContractResolver resolver,
        SymbolDefinition symbol,
        BackfillRequest request,
        CancellationToken cancellationToken,
        IDataCatalog? stitchedBarCatalog,
        TaifexHolidayCalendar? holidays,
        SymbolSettingsStore? symbolSettings)
    {
        var sessionRuns = new List<ContinuousBackfillSummary>();
        foreach (var session in MarketDataBackfillSessions.ResolveFubonStorageSessions(request.Session))
        {
            var perSession = await BackfillContinuousAsync(
                marketData,
                resolver,
                symbol,
                MarketDataBackfillSessions.WithSession(request, session),
                cancellationToken,
                stitchedBarCatalog: null,
                holidays: holidays,
                symbolSettings: symbolSettings).ConfigureAwait(false);
            sessionRuns.Add(perSession);
        }

        return CombineContinuousSummaries(symbol.Symbol, sessionRuns);
    }

    internal static ContinuousBackfillSummary CombineContinuousSummaries(
        string symbol,
        IReadOnlyList<ContinuousBackfillSummary> sessionRuns)
    {
        if (sessionRuns.Count == 0)
        {
            return ContinuousBackfillSummary.Failed(symbol, "No session backfills were run.");
        }

        var segments = sessionRuns.SelectMany(r => r.Segments).ToList();
        var totalRows = sessionRuns.Sum(r => r.TotalRowsWritten);
        var succeeded = segments.Count(s => s.Succeeded);
        var requested = segments.Count;
        var stitched = sessionRuns
            .Where(r => r.StitchedBarCount is not null)
            .Select(r => r.StitchedBarCount!.Value)
            .DefaultIfEmpty()
            .Sum();

        int? stitchedCount = sessionRuns.Any(r => r.StitchedBarCount is not null) ? stitched : null;
        var errors = sessionRuns
            .Where(r => !string.IsNullOrWhiteSpace(r.Error))
            .Select(r => r.Error)
            .ToList();

        return new ContinuousBackfillSummary(
            symbol,
            requested,
            succeeded,
            totalRows,
            stitchedCount,
            segments,
            errors.Count > 0 ? string.Join("; ", errors) : succeeded == 0 ? "No monthly contracts were downloaded." : null);
    }

    internal static FubonDirectoryEntry BuildFubonEntry(SymbolDefinition symbol, ContinuousContractSegment segment)
    {
        var config = symbol.ContinuousConfig!;
        var broker = segment.BrokerSymbol ?? segment.CanonicalSymbol;
        var product = config.ContractCodePrefix;
        if (string.IsNullOrWhiteSpace(product))
        {
            product = config.RootSymbol.Length >= 3 ? config.RootSymbol[..3] : config.RootSymbol;
        }

        return new FubonDirectoryEntry
        {
            InstrumentId = broker,
            AssetClass = FubonQuoteAssetClass.Future,
            BrokerSymbol = broker,
            Name = $"{config.RootSymbol} {segment.ExpiryYyyyMm}",
            Product = product,
            ContractMonth = segment.ExpiryYyyyMm,
            Exchange = symbol.Exchange,
            Continuous = false,
        };
    }

    private static UtcNanoseconds TaipeiMidnightNs(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        var utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Taipei);
        return new UtcNanoseconds(new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeMilliseconds() * 1_000_000L);
    }

    private static DateOnly ToTaipeiDate(UtcNanoseconds timestamp)
    {
        var local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(timestamp.Value / 1_000_000L),
            Taipei);
        return DateOnly.FromDateTime(local.DateTime);
    }

    private static DateOnly ToTaipeiDateInclusive(UtcNanoseconds endExclusive)
    {
        if (endExclusive.Value <= 0)
        {
            return DateOnly.MinValue;
        }

        var lastNs = endExclusive.Value - 1;
        var local = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeMilliseconds(lastNs / 1_000_000L),
            Taipei);
        return DateOnly.FromDateTime(local.DateTime);
    }
}