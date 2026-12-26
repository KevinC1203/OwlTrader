namespace QuantTrading.DataCatalog.Taifex;

public sealed class TaifexDailySalesDownloader
{
    private readonly HttpClient _http;

    public TaifexDailySalesDownloader(HttpClient http) => _http = http ?? throw new ArgumentNullException(nameof(http));

    public async Task<IReadOnlyList<DateOnly>> DiscoverTradingDaysAsync(
        DateOnly probeFromTaipei,
        int maxTradingDays,
        CancellationToken cancellationToken)
    {
        var listingHtml = await GetListingHtmlAsync(cancellationToken).ConfigureAwait(false);
        var fromHtml = TaifexDailyDownloadDiscovery.ParseDailyZipLinksFromHtml(listingHtml);
        if (fromHtml.Count >= Math.Min(maxTradingDays, 5))
        {
            return fromHtml.OrderBy(d => d).TakeLast(maxTradingDays).OrderByDescending(d => d).ToList();
        }

        var discovered = new List<DateOnly>();
        foreach (var day in TaifexDailyDownloadDiscovery.EnumerateRecentCalendarDays(probeFromTaipei, 60))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TaifexDailyDownloadDiscovery.IsProbablyWeekend(day))
            {
                continue;
            }

            if (await ZipExistsAsync(day, cancellationToken).ConfigureAwait(false))
            {
                discovered.Add(day);
                if (discovered.Count >= maxTradingDays)
                {
                    break;
                }
            }
        }

        foreach (var day in fromHtml)
        {
            if (discovered.Contains(day))
            {
                continue;
            }

            discovered.Add(day);
        }

        return discovered.OrderBy(d => d).TakeLast(maxTradingDays).OrderByDescending(d => d).ToList();
    }

    public async Task<byte[]> DownloadDailyZipAsync(DateOnly tradingDay, CancellationToken cancellationToken)
    {
        var url = TaifexDailyDownloadDiscovery.BuildDailyZipUrl(tradingDay);
        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException($"找不到 {tradingDay:yyyy-MM-dd} 的成交 ZIP。", url);
        }

        TaifexDailyDownloadDiscovery.EnsureNotCloudflareBlocked(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> GetListingHtmlAsync(CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(TaifexDailyDownloadDiscovery.ListingPageUrl, cancellationToken)
            .ConfigureAwait(false);
        TaifexDailyDownloadDiscovery.EnsureNotCloudflareBlocked(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> ZipExistsAsync(DateOnly tradingDay, CancellationToken cancellationToken)
    {
        var url = TaifexDailyDownloadDiscovery.BuildDailyZipUrl(tradingDay);
        using var request = new HttpRequestMessage(HttpMethod.Head, url);
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }

        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            TaifexDailyDownloadDiscovery.EnsureNotCloudflareBlocked(response);
            return false;
        }

        return response.IsSuccessStatusCode;
    }
}

public static class TaifexHttpClientFactory
{
    public static HttpClient Create(HttpMessageHandler? handler = null)
    {
        var dispose = handler is null;
        handler ??= new HttpClientHandler();
        var client = new HttpClient(handler, disposeHandler: dispose);
        client.Timeout = TimeSpan.FromMinutes(3);
        foreach (var (key, value) in TaifexDailyDownloadDiscovery.DefaultBrowserHeaders())
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(key, value);
        }

        return client;
    }
}