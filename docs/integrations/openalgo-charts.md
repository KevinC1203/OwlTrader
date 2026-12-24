# OpenAlgo Charts (Desktop embed)

Status: integration scaffold for OwlTrader Desktop (not a full charting workstation; see [ARCHITECTURE.md](../ARCHITECTURE.md) MVP boundary).

## Upstream

- Library: [marketcalls/openalgo-charts](https://github.com/marketcalls/openalgo-charts) **2.7.5** (Apache-2.0)
- Host UI: `createWidget` + trade tier (`OrderEngine` / chart `trading` layer)
- License text: see [THIRD_PARTY_NOTICES](../../THIRD_PARTY_NOTICES.md)

## Build

```bash
cd src/QuantTrading.Desktop/charts-host
npm ci
npm run build
```

CI runs the same step before `dotnet build`. Output lands in `charts-host/dist/` and is copied with the Desktop publish output.

## Runtime architecture

1. `ChartLoopbackHost` (Kestrel on `127.0.0.1`, random port) serves static `dist/` and JSON/SSE APIs.
2. WebView2 loads `index.html`, which boots the widget and `OwlTraderDataFeed` / `OwlTraderOrderFeed` adapters.
3. Data:
   - **History**: `ParquetDataCatalog` via `GET /api/bars`
   - **Live**: `IMarketDataView.GetLastBar` polled on the chart hub (~300ms) → `GET /api/stream/bars` (SSE)
4. Trading:
   - Orders go through `TradingApplicationService.SubmitManualOrderAsync` / `CancelManualOrderAsync` only.
   - Default **analyzer** mode + optional WPF gate checkbox (“Arm chart orders”).
   - MVP supports **MARKET** and **LIMIT** only (no SL/SL-M/bracket/modify).

## Loopback API (local only)

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/api/config` | Default symbol/exchange/tickSize |
| GET | `/api/bars` | Historical OHLCV (`time` = UTC seconds) |
| GET | `/api/bars/page` | Paged history |
| GET | `/api/symbols/search?q=` | Instrument search (from `instruments.taifex.json`) |
| GET | `/api/stream/bars` | SSE live bar updates |
| GET | `/api/trading/snapshot?accountId=` | Open orders + positions for chart lines |
| POST | `/api/trading/place` | Place order (maps to domain `OrderRequest`) |
| POST | `/api/trading/cancel` | Cancel by domain `OrderId` |

## Desktop usage

1. Start simulation or multi-account demo (same as existing MVP buttons).
2. Select an account in the combo box (feeds chart account id).
3. Click **Start chart host**, then use the embedded terminal.

## Known limits

- Intervals: catalog/live path is **1m** only until additional bar types are specified.
- Order amend/replace and stop types are rejected at the adapter (REQ-002 MVP).
- WebView2 requires a Windows desktop runtime; Linux CI compiles but does not host WebView2.