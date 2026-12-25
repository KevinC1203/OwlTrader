using QuantTrading.Abstractions;
using QuantTrading.Adapters.Fubon;

namespace QuantTrading.Adapters.Fubon.Tests;

public sealed class FubonNeoBrokerSymbolSpecProviderTests
{
    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC06_SearchByChineseName_ReturnsHits()
    {
        var gateway = new FixtureFubonQuoteGateway(
            directory:
            [
                new FubonDirectoryEntry
                {
                    InstrumentId = "TXFA7",
                    AssetClass = FubonQuoteAssetClass.Future,
                    BrokerSymbol = "TXFA7",
                    Name = "臺股期貨",
                    Product = "TXF",
                    Exchange = "TAIFEX",
                },
            ]);
        await gateway.ConnectAsync(MinimalOptions(), CancellationToken.None);
        var provider = new FubonNeoBrokerSymbolSpecProvider(gateway);

        var hits = await provider.SearchAsync("臺股", CancellationToken.None);

        Assert.Contains(hits, h => string.Equals(h.Symbol, "TXFA7", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC07_WhenDisconnected_SearchReturnsEmpty()
    {
        var gateway = new FixtureFubonQuoteGateway();
        var provider = new FubonNeoBrokerSymbolSpecProvider(gateway);

        var hits = await provider.SearchAsync("TXF", CancellationToken.None);

        Assert.Empty(hits);
    }

    [Fact]
    public async Task REQ_SymbolBrokerSpec_AC08_GetSpec_UsesTickerSnapshot()
    {
        var gateway = new FixtureFubonQuoteGateway(
            tickers: new Dictionary<string, FubonSymbolTickerSnapshot>(StringComparer.OrdinalIgnoreCase)
            {
                ["TXFA7"] = new FubonSymbolTickerSnapshot
                {
                    Symbol = "TXFA7",
                    ResolvedSymbol = "TXFA7",
                    Name = "臺股期貨",
                    Product = "TXF",
                    Exchange = "TAIFEX",
                    ContractSize = 200,
                    TickNum = 1,
                    Currency = "TWD",
                    AssetClass = FubonQuoteAssetClass.Future,
                },
            },
            products:
            [
                new FubonProductSpecEntry
                {
                    Product = "TXF",
                    Name = "臺股期貨",
                    ContractSize = 200,
                    TickNum = 1,
                    AssetClass = FubonQuoteAssetClass.Future,
                },
            ]);
        await gateway.ConnectAsync(MinimalOptions(), CancellationToken.None);
        var provider = new FubonNeoBrokerSymbolSpecProvider(gateway);

        BrokerSymbolSpecResult spec = await provider.GetSpecAsync("TXFA7", "TAIFEX", CancellationToken.None);

        Assert.True(spec.Found);
        Assert.Equal(200m, spec.Spec!.BigPointValue);
    }

    private static FubonNeoConnectionOptions MinimalOptions() =>
        new()
        {
            LoginMode = FubonNeoLoginMode.ApiKey,
            UserId = "A123456789",
            ApiKey = "fixture-key",
            CertPath = "/tmp/fixture.p12",
            CertPassword = "cert",
            BranchNo = "001",
            AccountNumber = "1234567",
            AccountName = "Fixture",
            AccountType = "F",
        };
}