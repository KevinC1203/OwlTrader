# Local NuGet feed — Fubon Neo SDK

The **FubonNeo** package (v2.5.0) is not on nuget.org. CI downloads it before restore.

Local development:

```bash
mkdir -p packages/nuget
curl -fsSL -o /tmp/FubonNeo.zip "https://www.fbs.com.tw/TradeAPI_SDK/fubon_binary/FubonNeo.2.5.0.nupkg.zip"
unzip -j /tmp/FubonNeo.zip -d packages/nuget
```

See [Fubon Trade API llms.txt](https://www.fbs.com.tw/TradeAPI/llms.txt).