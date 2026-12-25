using FubonNeo.Sdk;
using QuantTrading.Abstractions.RuntimeLogging;
using QuantTrading.Adapters.Fubon;
using QuantTrading.Domain;
using QuantTrading.TradingCalendar;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoFutOptFilledHistoryAggregatorTests
{
    private static readonly string InstrumentsPath = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "config", "instruments.taifex.json"));

    private static readonly AccountId Account = new("paper-1");

    [Fact]
    public void REQ011_FilledHistory_AllMarketTypesFail_ThrowsAndLogsError()
    {
        var logs = new TestRuntimeLogSink();
        const string brokerError = "此 API KEY 未授權該功能";

        var ex = Assert.Throws<InvalidOperationException>(() =>
            QueryAllMarkets(
                logs,
                _ => new FubonNeoFutOptFilledHistoryAggregator.FilledHistoryAttempt(false, brokerError, null)));

        Assert.Contains(brokerError, ex.Message, StringComparison.Ordinal);
        Assert.Contains("Future", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Option", ex.Message, StringComparison.Ordinal);

        var apiErrors = logs.Query(new RuntimeLogQueryOptions(
            Category: RuntimeLogCategory.Api,
            MinLevel: RuntimeLogLevel.Error,
            Limit: 20));
        Assert.Equal(4, apiErrors.Count);
        Assert.All(apiErrors, e => Assert.Contains("FilledHistory failed", e.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void REQ011_FilledHistory_PartialFailure_ReturnsFutureFillsAndLogsWarning()
    {
        var logs = new TestRuntimeLogSink();
        var futureFill = SampleFutFill();
        var fills = QueryAllMarkets(
            logs,
            marketType => marketType == FutOptMarketType.Future
                ? new FubonNeoFutOptFilledHistoryAggregator.FilledHistoryAttempt(true, null, [futureFill])
                : new FubonNeoFutOptFilledHistoryAggregator.FilledHistoryAttempt(false, "未授權", null));

        Assert.Single(fills);
        var apiLogs = logs.Query(new RuntimeLogQueryOptions(Category: RuntimeLogCategory.Api, Limit: 20));
        Assert.Equal(3, apiLogs.Count);
        Assert.All(apiLogs, e => Assert.Equal(RuntimeLogLevel.Warn, e.Level));
    }

    [Fact]
    public void REQ011_FilledHistory_AllSucceedEmpty_ReturnsEmptyWithoutThrowing()
    {
        var logs = new TestRuntimeLogSink();
        var fills = QueryAllMarkets(
            logs,
            _ => new FubonNeoFutOptFilledHistoryAggregator.FilledHistoryAttempt(true, null, []));

        Assert.Empty(fills);
        Assert.Empty(logs.Query(new RuntimeLogQueryOptions(Category: RuntimeLogCategory.Api, Limit: 10)));
    }

    [Fact]
    public void REQ011_FilledHistory_ThrownException_TreatedAsFailureForMarket()
    {
        var logs = new TestRuntimeLogSink();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            QueryAllMarkets(
                logs,
                _ => throw new InvalidOperationException("bad date format")));

        Assert.Contains("bad date format", ex.Message, StringComparison.Ordinal);
    }

    private sealed class TestRuntimeLogSink : IRuntimeLogSink
    {
        private readonly List<RuntimeLogEntry> _entries = [];
        private long _id;

        public long LatestId => _entries.Count == 0 ? 0 : _entries[^1].Id;

        public RuntimeLogEntry Append(RuntimeLogCategory category, RuntimeLogLevel level, string source, string message, object? detail = null)
        {
            var entry = new RuntimeLogEntry(++_id, DateTimeOffset.UtcNow, category, level, source, message, detail);
            _entries.Add(entry);
            return entry;
        }

        public IReadOnlyList<RuntimeLogEntry> Query(RuntimeLogQueryOptions options) =>
            _entries.Where(e => options.Category is null || e.Category == options.Category)
                .Where(e => options.MinLevel is null || e.Level >= options.MinLevel)
                .ToList();

        public void Clear(RuntimeLogCategory? category = null) => _entries.Clear();
    }

    private static IReadOnlyList<Fill> QueryAllMarkets(
        TestRuntimeLogSink logs,
        Func<FutOptMarketType, FubonNeoFutOptFilledHistoryAggregator.FilledHistoryAttempt> query) =>
        FubonNeoFutOptFilledHistoryAggregator.Query(
            query,
            Account,
            "2026/12/24",
            "2026/12/25",
            TaifexInstrumentSpecificationSource.LoadFromFile(InstrumentsPath),
            logs,
            () => new UtcNanoseconds(1));

    private static FutOptFilledData SampleFutFill() =>
        new(
            date: "2026/12/10",
            branchNo: "1",
            account: "2",
            orderNo: "3",
            seqNo: null,
            symbol: "FITX",
            buySell: BsAction.Buy,
            filledNo: "4",
            filledAvgPrice: 100,
            filledLot: 1,
            filledPrice: 100,
            orderType: FutOptOrderType.Auto,
            filledTime: "09:01:02",
            expiryDate: "202612",
            strikePrice: null,
            callPut: null,
            symbolLeg2: null,
            expiryDateLeg2: null,
            strikePriceLeg2: null,
            callPutLeg2: null,
            buySellLeg2: null,
            userDef: "M1");
}