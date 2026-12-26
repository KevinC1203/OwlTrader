namespace QuantTrading.DataCatalog.Taifex;

public sealed class TaifexCloudflareBlockedException : Exception
{
    public TaifexCloudflareBlockedException()
        : base("期交所網站目前無法自動下載（Cloudflare 阻擋）。請改從瀏覽器手動下載 Daily_YYYY_MM_DD.zip 或 .rpt，並使用「匯入本機資料夾」。")
    {
    }
}