using QuantTrading.DataCatalog.Taifex;

namespace QuantTrading.DataCatalog.Tests;

public sealed class TaifexDailySalesDownloaderTakeLastTests
{
    [Fact]
    public async Task REQ_SymbolSettings_AC34_DiscoverTradingDays_UsesNewestDaysFromHtml()
    {
        const string html = """
            <a href="/file/taifex/Dailydownload/Dailydownload/Daily_2025_12_20.zip">20</a>
            <a href="/file/taifex/Dailydownload/Dailydownload/Daily_2025_12_26.zip">26</a>
            <a href="/file/taifex/Dailydownload/Dailydownload/Daily_2025_12_24.zip">24</a>
            """;

        var handler = new StubHttpHandler(req =>
        {
            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new StringContent(html),
                };
            }

            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        });
        using var client = TaifexHttpClientFactory.Create(handler);
        var downloader = new TaifexDailySalesDownloader(client);
        var days = await downloader.DiscoverTradingDaysAsync(new DateOnly(2025, 12, 26), 2, CancellationToken.None);
        Assert.Equal(2, days.Count);
        Assert.Equal(new DateOnly(2025, 12, 26), days[0]);
        Assert.Equal(new DateOnly(2025, 12, 24), days[1]);
    }

    private sealed class StubHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(_respond(request));
    }
}