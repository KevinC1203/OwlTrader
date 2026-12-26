namespace QuantTrading.DataCatalog.Taifex;

using System.Globalization;
using System.Text.RegularExpressions;

public static class TaifexDailyDownloadDiscovery
{
    public const string ListingPageUrl = "https://www.taifex.com.tw/cht/3/dlFutPrevious30DaysSalesData";

    public const string ZipUrlTemplate =
        "https://www.taifex.com.tw/file/taifex/Dailydownload/Dailydownload/Daily_{0}.zip";

    private static readonly Regex ZipLinkRegex = new(
        @"Daily_(\d{4})_(\d{2})_(\d{2})\.zip",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyDictionary<string, string> DefaultBrowserHeaders() =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["User-Agent"] =
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
            ["Accept"] = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
            ["Accept-Language"] = "zh-TW,zh;q=0.9,en;q=0.8",
            ["Referer"] = ListingPageUrl,
        };

    public static string BuildDailyZipUrl(DateOnly tradingDay) =>
        string.Format(
            CultureInfo.InvariantCulture,
            ZipUrlTemplate,
            $"{tradingDay.Year}_{tradingDay.Month:D2}_{tradingDay.Day:D2}");

    public static IReadOnlyList<DateOnly> ParseDailyZipLinksFromHtml(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var dates = new SortedSet<DateOnly>();
        foreach (Match match in ZipLinkRegex.Matches(html))
        {
            if (!int.TryParse(match.Groups[1].Value, out var year)
                || !int.TryParse(match.Groups[2].Value, out var month)
                || !int.TryParse(match.Groups[3].Value, out var day))
            {
                continue;
            }

            try
            {
                dates.Add(new DateOnly(year, month, day));
            }
            catch (ArgumentOutOfRangeException)
            {
            }
        }

        return dates.ToList();
    }

    public static IEnumerable<DateOnly> EnumerateRecentCalendarDays(DateOnly startInclusive, int calendarDaysBack)
    {
        for (var i = 0; i < calendarDaysBack; i++)
        {
            yield return startInclusive.AddDays(-i);
        }
    }

    public static bool IsProbablyWeekend(DateOnly day) =>
        day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;

    public static void EnsureNotCloudflareBlocked(HttpResponseMessage response)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            if (response.Headers.TryGetValues("cf-mitigated", out _))
            {
                throw new TaifexCloudflareBlockedException();
            }

            throw new TaifexCloudflareBlockedException();
        }
    }
}