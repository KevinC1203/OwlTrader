# OpenAlgo Charts (Desktop embed)

Status: Desktop shell for OwlTrader. Charting remains the OpenAlgo widget; login, backtest, instruments, and system settings share the same WebView2 page.

## Upstream

- Library: [marketcalls/openalgo-charts](https://github.com/marketcalls/openalgo-charts) **2.7.5** (Apache-2.0)
- Host UI: `createWidget` + trade tier (`OrderEngine` / chart `trading` layer)
- Settings chrome uses `widgetTokens` / `applyTokens` / `injectWidgetStyles` (`--oac-*`)
- License text: see [THIRD_PARTY_NOTICES](../../THIRD_PARTY_NOTICES.md)

## Build

```bash
cd src/QuantTrading.Desktop/charts-host
npm ci
npm run build
```

CI runs the same step before `dotnet build`. Output lands in `charts-host/dist/` and is copied with the Desktop publish output.

## Runtime architecture

1. Desktop starts `ChartLoopbackHost` on `127.0.0.1` (random port) and loads the fullscreen WebView2 shell.
2. The shell serves `dist/` plus chart, settings, runtime, backtest, import, and native file-dialog APIs.
3. Chart data:
   - **History**: `ParquetDataCatalog` via `GET /api/bars` (`1m` and `1d`). Desktop may backfill missing adopted symbols from Fubon when a quote session is connected and coverage is incomplete.
   - **Live**: Trading kernel last bar, or quote-session forming bars from Fubon `trades`, polled on the chart hub (~300ms) → `GET /api/stream/bars` (SSE)
4. Trading:
   - Orders go through `TradingApplicationService.SubmitManualOrderAsync` / `CancelManualOrderAsync` only.
   - Default **analyzer** mode + optional chart-toolbar gate (“Arm chart orders”).
   - MVP supports **MARKET** and **LIMIT** only (no SL/SL-M/bracket/modify).

## Local settings directory

Default root: `%LocalAppData%/OwlTrader/config/` (`DesktopConfigLayout.DefaultRootDirectory()`).

On first launch the host copies repository templates into this directory. Later UI reads and writes stay in the local directory.

| File | Purpose |
|------|---------|
| `brokers.json` | Broker client, adapter, `connectionRef`, optional `fubonAccount` identifiers |
| `accounts.json` | Account binding |
| `runtime.json` | Bar convention and staleness |
| `catalog.json` | Catalog root; `instrumentsConfigPath` points at the local overlay |
| `risk.limits.json` | Live risk limits (`RiskLimitsFile.LoadRequired`) |
| `execution-reconciliation.json` | Reconciliation bounds |
| `instruments.taifex.json` | Local instruments overlay (REQ-000). The repository file is import-only. |
| `instruments.catalog.json` | Adopted Fubon directory rows for quotes and parquet (`verified: false`). |
| `backtest.profile.json` | Last backtest form values |

Passwords, certificate passwords, and API keys are stored in Windows Credential Manager under `OwlTrader/Fubon/{connectionRef}/{field}`. They are never written to the repository. Linux CI uses an in-memory secret store.

Live start from the local directory refuses to run when required runtime/risk/broker fields are missing or any overlay product has `verified: false`. The UI surfaces those errors and does not invent defaults.

## Loopback API (local only)

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/api/config` | Default symbol/exchange/tickSize |
| GET | `/api/bars` | Historical OHLCV (`time` = UTC seconds) |
| GET | `/api/bars/page` | Paged history |
| GET | `/api/symbols/search?q=` | Instrument search (overlay plus adopted local catalog) |
| POST | `/api/marketdata/session/start` | Quote login only; does not start Live |
| GET | `/api/instruments/remote` | Fubon futures/options/stocks directory |
| POST | `/api/instruments/adopt` | Add a directory row to the local catalog |
| POST | `/api/marketdata/backfill` | Merge Tick / 1m / 1d into local parquet |
| GET | `/api/stream/bars` | SSE live bar updates |
| GET | `/api/trading/snapshot?accountId=` | Open orders + positions for chart lines |
| POST | `/api/trading/place` | Place order (maps to domain `OrderRequest`) |
| POST | `/api/trading/cancel` | Cancel by domain `OrderId` |
| GET | `/api/settings/manifest` | Local path and live-gate status |
| GET/PUT | `/api/settings/{document}` | brokers, accounts, runtime, catalog, risk, reconciliation, instruments, backtest.profile |
| GET/PUT | `/api/settings/secrets/{connectionRef}` | Masked secret metadata / Credential Manager update |
| POST | `/api/runtime/live/start` \| `/api/runtime/stop` | Live or stop |
| POST | `/api/runtime/demo/start` | Multi-account example demo |
| PUT | `/api/runtime/selected-account` | Chart account |
| POST | `/api/backtest/run` | Run backtest from the saved profile |
| POST | `/api/catalog/import` | Catalog import |
| POST | `/api/dialog/open-file` | Native certificate/CSV/folder picker |

## Desktop usage

1. Launch OwlTrader Desktop. The chart host starts automatically.
2. Fill login, instruments, and system settings in the shell. Save before starting Live.
3. Use **啟動 Live** only after overlay products are verified and required files pass validation.
4. Select the chart account from the top navigation bar (far right).

## Known limits

- Intervals: chart history supports **1m** and **1d**. Tick parquet is stored for the latest Fubon session and subsequent live trades.
- Stock and option **orders** stay denied until REQ-013 is approved. Quotes and parquet storage are allowed.
- Order amend/replace and stop types are rejected at the adapter (REQ-002 MVP).
- WebView2 requires a Windows desktop runtime; Linux CI compiles but does not host WebView2.
- Changing `catalog.json` takes effect for chart history after the Desktop host is restarted.
