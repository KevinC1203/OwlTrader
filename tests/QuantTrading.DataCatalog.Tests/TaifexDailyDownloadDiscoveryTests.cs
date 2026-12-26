using System.Net;
using QuantTrading.DataCatalog.Taifex;

namespace QuantTrading.DataCatalog.Tests;

public sealed class TaifexDailyDownloadDiscoveryTests
{
    [Fact]
    public void REQ_SymbolSettings_AC29_HtmlDiscovery_ExtractsDailyZipDates()
    {
        const string html = """
            <a href="https://www.taifex.com.tw/file/taifex/Dailydownload/Dailydownload/Daily_2025_12_26.zip">26</a>
            <a href="/file/taifex/Dailydownload/Dailydownload/Daily_2025_12_24.zip">24</a>
            """;

        var dates = TaifexDailyDownloadDiscovery.ParseDailyZipLinksFromHtml(html);
        Assert.Equal(2, dates.Count);
        Assert.Contains(new DateOnly(2025, 12, 26), dates);
        Assert.Contains(new DateOnly(2025, 12, 24), dates);
    }

    [Fact]
    public void REQ_SymbolSettings_AC30_Cloudflare403_ThrowsTraditionalChineseMessage()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
        response.Headers.TryAddWithoutValidation("cf-mitigated", "challenge");
        var ex = Assert.Throws<TaifexCloudflareBlockedException>(() =>
            TaifexDailyDownloadDiscovery.EnsureNotCloudflareBlocked(response));
        Assert.Contains("Cloudflare", ex.Message, StringComparison.Ordinal);
        Assert.Contains("本機資料夾", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task REQ_SymbolSettings_AC31_Downloader_FallbackProbesHeadForZip()
    {
        var headUrls = new List<string>();
        var handler = new StubHttpHandler(req =>
        {
            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsoluteUri.Contains("dlFutPrevious30DaysSalesData"))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html></html>"),
                };
            }

            if (req.Method == HttpMethod.Head)
            {
                headUrls.Add(req.RequestUri!.AbsoluteUri);
                var ok = req.RequestUri.AbsoluteUri.Contains("Daily_2025_12_24.zip");
                return new HttpResponseMessage(ok ? HttpStatusCode.OK : HttpStatusCode.NotFound);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var client = TaifexHttpClientFactory.Create(handler);
        var downloader = new TaifexDailySalesDownloader(client);
        var days = await downloader.DiscoverTradingDaysAsync(new DateOnly(2025, 12, 26), 5, CancellationToken.None);
        Assert.Contains(new DateOnly(2025, 12, 24), days);
        Assert.True(headUrls.Count > 0);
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