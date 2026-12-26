namespace QuantTrading.Application.Taifex;

using QuantTrading.DataCatalog;
using QuantTrading.DataCatalog.Storage;
using QuantTrading.DataCatalog.Taifex;
using QuantTrading.DataEngine;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

public sealed class TaifexDailySalesImportRequest
{
    public bool RedownloadExisting { get; init; }

    public string? ProductFilter { get; init; }

    public string? LocalFolderPath { get; init; }

    public int MaxTradingDays { get; init; } = 30;
}

public sealed class TaifexDailySalesImportSummary
{
    public bool Succeeded { get; init; }

    public string Message { get; init; } = string.Empty;

    public int DatesRequested { get; init; }

    public int DatesDownloaded { get; init; }

    public int DatesSkippedExisting { get; init; }

    public int DatesFailed { get; init; }

    public int TradesParsed { get; init; }

    public int TicksStored { get; init; }

    public int BarsStored { get; init; }

    public IReadOnlyList<string> StoredInstrumentIds { get; init; } = [];

    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class TaifexDailySalesImportService
{
    private static readonly TimeSpan TaipeiOffset = TimeSpan.FromHours(8);

    private readonly ParquetDataCatalog _catalog;
    private readonly LocalInstrumentCatalogStore _localCatalog;
    private readonly TaifexImportStateStore _state;
    private readonly TaifexRptInstrumentResolver _resolver;
    private readonly TaifexDailySalesDownloader? _downloader;

    public TaifexDailySalesImportService(
        ParquetDataCatalog catalog,
        LocalInstrumentCatalogStore localCatalog,
        TaifexMarketDataSpecLookup taifexLookup,
        HttpMessageHandler? httpHandler = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _localCatalog = localCatalog ?? throw new ArgumentNullException(nameof(localCatalog));
        _state = new TaifexImportStateStore(catalog.Store.RootDirectory);
        _resolver = new TaifexRptInstrumentResolver(taifexLookup);
        _downloader = new TaifexDailySalesDownloader(TaifexHttpClientFactory.Create(httpHandler));
    }

    public async Task<TaifexDailySalesImportSummary> ImportAsync(
        TaifexDailySalesImportRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var warnings = new List<string>();
        var storedInstruments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tradesParsed = 0;
        var ticksStored = 0;
        var barsStored = 0;
        var downloaded = 0;
        var readDays = 0;
        var skipped = 0;
        var failed = 0;

        IReadOnlyList<DateOnly> tradingDays;
        var localFolder = request.LocalFolderPath?.Trim();
        var isLocalImport = !string.IsNullOrWhiteSpace(localFolder);
        if (!string.IsNullOrWhiteSpace(localFolder))
        {
            if (!Directory.Exists(localFolder))
            {
                return Failed($"找不到本機資料夾：{localFolder}");
            }

            tradingDays = DiscoverLocalTradingDays(localFolder);
        }
        else
        {
            if (_downloader is null)
            {
                return Failed("未設定 HTTP 下載器。");
            }

            try
            {
                var today = DateOnly.FromDateTime(DateTime.UtcNow.Add(TaipeiOffset));
                tradingDays = await _downloader
                    .DiscoverTradingDaysAsync(today, request.MaxTradingDays, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TaifexCloudflareBlockedException ex)
            {
                return Failed(ex.Message);
            }
        }

        foreach (var day in tradingDays)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!request.RedownloadExisting && _state.IsTradingDayImported(day))
            {
                skipped++;
                continue;
            }

            try
            {
                var rptBytes = await LoadRptBytesForDayAsync(day, localFolder, cancellationToken).ConfigureAwait(false);
                var parse = TaifexDailySalesRptParser.ParseBytes(rptBytes, request.ProductFilter);
                tradesParsed += parse.Rows.Count;
                var dayStats = await PersistRowsAsync(parse.Rows, cancellationToken).ConfigureAwait(false);
                ticksStored += dayStats.Ticks;
                barsStored += dayStats.Bars;
                foreach (var id in dayStats.Instruments)
                {
                    storedInstruments.Add(id);
                }

                if (isLocalImport)
                {
                    readDays++;
                }
                else
                {
                    downloaded++;
                }

                _state.MarkTradingDayImported(day);
            }
            catch (FileNotFoundException)
            {
                skipped++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException)
            {
                failed++;
                warnings.Add($"{day:yyyy-MM-dd}：{ex.Message}");
            }
        }

        var message = isLocalImport
            ? $"完成：讀取 {readDays} 日、略過 {skipped} 日、失敗 {failed} 日；"
              + $"解析 {tradesParsed} 筆成交，寫入 {ticksStored} 筆 tick、{barsStored} 根 1 分 K；"
              + $"商品 {storedInstruments.Count} 個。"
            : $"完成：下載 {downloaded} 日、略過 {skipped} 日、失敗 {failed} 日；"
              + $"解析 {tradesParsed} 筆成交，寫入 {ticksStored} 筆 tick、{barsStored} 根 1 分 K；"
              + $"商品 {storedInstruments.Count} 個。";

        return new TaifexDailySalesImportSummary
        {
            Succeeded = failed == 0 || storedInstruments.Count > 0,
            Message = message,
            DatesRequested = tradingDays.Count,
            DatesDownloaded = downloaded,
            DatesSkippedExisting = skipped,
            DatesFailed = failed,
            TradesParsed = tradesParsed,
            TicksStored = ticksStored,
            BarsStored = barsStored,
            StoredInstrumentIds = storedInstruments.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList(),
            Warnings = warnings,
        };
    }

    private async Task<byte[]> LoadRptBytesForDayAsync(
        DateOnly day,
        string? localFolder,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(localFolder))
        {
            return await ReadLocalRptOrZipAsync(localFolder, day, cancellationToken).ConfigureAwait(false);
        }

        if (_downloader is null)
        {
            throw new InvalidOperationException("HTTP downloader unavailable.");
        }

        var zip = await _downloader.DownloadDailyZipAsync(day, cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream(zip);
        return TaifexDailySalesZipReader.ExtractRptFromZip(ms);
    }

    private static async Task<byte[]> ReadLocalRptOrZipAsync(
        string folder,
        DateOnly day,
        CancellationToken cancellationToken)
    {
        var stamp = $"{day:yyyy}_{day:MM}_{day:dd}";
        var zipName = $"Daily_{stamp}.zip";
        var rptName = $"Daily_{stamp}.rpt";
        var csvName = $"Daily_{stamp}.csv";
        var zipPath = Path.Combine(folder, zipName);
        if (File.Exists(zipPath))
        {
            await using var fs = File.OpenRead(zipPath);
            return TaifexDailySalesZipReader.ExtractSalesDataFromZip(fs);
        }

        var exactCsv = Path.Combine(folder, csvName);
        if (File.Exists(exactCsv))
        {
            return await File.ReadAllBytesAsync(exactCsv, cancellationToken).ConfigureAwait(false);
        }

        foreach (var dataPath in Directory.EnumerateFiles(folder, "*.*"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(dataPath);
            if (!ext.Equals(".rpt", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Path.GetFileName(dataPath).Contains(stamp, StringComparison.OrdinalIgnoreCase))
            {
                return await File.ReadAllBytesAsync(dataPath, cancellationToken).ConfigureAwait(false);
            }
        }

        var exactRpt = Path.Combine(folder, rptName);
        if (File.Exists(exactRpt))
        {
            return await File.ReadAllBytesAsync(exactRpt, cancellationToken).ConfigureAwait(false);
        }

        throw new FileNotFoundException($"本機資料夾找不到 {day:yyyy-MM-dd} 的 ZIP、RPT 或 CSV。", folder);
    }

    private static IReadOnlyList<DateOnly> DiscoverLocalTradingDays(string folder)
    {
        var days = new HashSet<DateOnly>();
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var ext = Path.GetExtension(file);
            if (!ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".rpt", StringComparison.OrdinalIgnoreCase)
                && !ext.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = Path.GetFileName(file);
            var match = System.Text.RegularExpressions.Regex.Match(
                name,
                @"Daily_(\d{4})_(\d{2})_(\d{2})",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            if (!match.Success)
            {
                continue;
            }

            if (int.TryParse(match.Groups[1].Value, out var y)
                && int.TryParse(match.Groups[2].Value, out var m)
                && int.TryParse(match.Groups[3].Value, out var d))
            {
                try
                {
                    days.Add(new DateOnly(y, m, d));
                }
                catch (ArgumentOutOfRangeException)
                {
                }
            }
        }

        return days.OrderByDescending(d => d).ToList();
    }

    private async Task<(int Ticks, int Bars, HashSet<string> Instruments)> PersistRowsAsync(
        IReadOnlyList<TaifexDailySalesRptRow> rows,
        CancellationToken cancellationToken)
    {
        var ticksByInstrument = new Dictionary<string, List<TradeTick>>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (!_resolver.TryResolve(row.ProductCode, row.ExpiryToken, out var resolved))
            {
                continue;
            }

            var storageCode = resolved.StorageCode;
            var tick = ToTradeTick(storageCode, row);
            if (!ticksByInstrument.TryGetValue(storageCode, out var list))
            {
                list = [];
                ticksByInstrument[storageCode] = list;
            }

            list.Add(tick);
            _localCatalog.UpsertTaifexFuture(
                resolved.BrokerMarketDataSymbol,
                resolved.DisplayName,
                resolved.MarketDataPrefix,
                resolved.ExpiryYyyyMm);
        }

        var tickCount = 0;
        var barCount = 0;
        foreach (var (storageCode, ticks) in ticksByInstrument)
        {
            var ordered = ticks.OrderBy(t => t.EventTimestamp.Value).ToList();
            await _catalog.MergeTicksAsync(
                ordered,
                new InstrumentId(storageCode),
                "taifex-daily-rpt",
                cancellationToken,
                CatalogDataSourceIds.Taifex).ConfigureAwait(false);
            tickCount += ordered.Count;

            var aggregator = new OneMinuteBarAggregator();
            var closedBars = new List<Bar>();
            foreach (var tick in ordered)
            {
                foreach (var bar in aggregator.OnTrade(tick, "taifex-daily-rpt"))
                {
                    if (bar.IsClosed)
                    {
                        closedBars.Add(bar);
                    }
                }
            }

            var trailing = aggregator.FlushForming();
            if (trailing is not null)
            {
                closedBars.Add(trailing);
            }
            if (closedBars.Count > 0)
            {
                await _catalog.MergeBarsAsync(
                    closedBars,
                    new InstrumentId(storageCode),
                    BarAggregation.OneMinute,
                    "taifex-daily-rpt",
                    cancellationToken,
                    CatalogDataSourceIds.Taifex).ConfigureAwait(false);
                barCount += closedBars.Count;
            }
        }

        return (tickCount, barCount, ticksByInstrument.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    private static TradeTick ToTradeTick(string instrumentId, TaifexDailySalesRptRow row)
    {
        var local = row.TradeDate.ToDateTime(row.TradeTime);
        var eventNs = new DateTimeOffset(local, TaipeiOffset).ToUnixTimeMilliseconds() * 1_000_000L;
        var ns = new UtcNanoseconds(eventNs);
        return new TradeTick
        {
            InstrumentId = new InstrumentId(instrumentId),
            Price = new Price(row.Price),
            Quantity = new Quantity(row.ContractVolume),
            AggressorSide = default,
            EventTimestamp = ns,
            ReceiveTimestamp = ns,
        };
    }

    private static TaifexDailySalesImportSummary Failed(string message) =>
        new() { Succeeded = false, Message = message };
}