# REQ-012 商品目錄、看盤行情與本機 Catalog
狀態：Approved v0.1（已核准 2026-12-24 Asia/Taipei）
通用規則：依 docs/README.md

## 1. 範圍

本需求涵蓋 Desktop 商品列表、富邦遠端目錄、看盤行情、歷史回補與本機 parquet。不含證券／選擇權下單（見 REQ-013）。

## 2. 商品目錄

- 遠端來源：富邦 `futopt.intraday.products`／`tickers`（期貨、選擇權）與 `stock.intraday.tickers`（上市 TWSE、上櫃 TPEx，分開查）。
- 遠端列先當目錄，使用者「加入本機」後才寫入 `%LocalAppData%/OwlTrader/config/instruments.catalog.json`。
- 加入時 `verified` 必須為 `false`。不得覆寫 repo `docs/config/instruments.taifex.json`。
- `InstrumentId`（行情 catalog）：
  - 期貨／選擇權：富邦日內 `symbol`（例如 `TXFA6`、選擇權日內代碼）
  - 證券：證券代號（例如 `2330`）
  - 連續月圖表專用：`TXF1!` 這類別名，`provenance=fubon-continuous`，禁止寫入回測權威 parquet
- 期貨歷史 K 的 `product` 使用富邦商品代號（`TXF`／`MXF`），對照來自目錄列的 `product` 欄，不把 overlay 內部代號 `TX` 直接當 `product`。

## 3. 回補與讀取

- 種類：`tick`、`1m`、`1d`。缺商品、種類、起迄日或盤別則拒絕，不填預設區間。
- 盤別：期貨／選擇權 `regular`／`afterhours`；證券只有日盤。
- 歷史 K 單次區間最多 364 曆日，超過則切段。
- 404 視為該段無資料，寫入 coverage no-data，避免重打。
- 1m 不以「缺分鐘」當洞；以交易日＋盤別是否已有列或已標 no-data 判斷。
- 1d 以交易日為單位。
- Tick：富邦只提供最近一個交易日；更早日期拒絕並說明。
- 試撮與證券 `serial=99999999` 盤後定價列不寫入權威 tick／1m。
- 讀圖先讀 parquet；coverage 完整則不呼叫歷史 API。
- 回補寫入前做合併去重：Bar 鍵 `(instrumentId, barType, start_ns)`；Tick 鍵 `(instrumentId, event_time_ns, sourceSequence 或 price+qty)`。
- 日 K `StartTimestamp`：該交易日台北 00:00 轉 UTC 奈秒；`EndTimestamp`：下一交易日開始。
- 價格與數量用 `decimal`。K 線時間戳為 `open`。

## 4. 看盤

- `POST /api/marketdata/session/start` 只登入行情，不啟動 Live。
- 未登入時遠端目錄、回補、訂閱回 409。
- 即時以 WebSocket `trades` 為準；非試撮成交更新圖表當根 1m，並批次 merge 寫入 tick parquet。
- 單一連線訂閱保守上限 300。

## 5. 驗收標準

| AC | 輸入 | 預期 |
|---|---|---|
| 01 | 遠套期貨 tickers fixture | 對出 `product`／`symbol`，不依賴寫死商品清單 |
| 02 | 連續月 `TXF1!` 回補 | 不寫入 `bars/TXF1!` 權威 parquet |
| 03 | 已有 1m parquet，回補另一區間 | 舊區間列仍在 |
| 04 | coverage 已完整 | 讀取不呼叫歷史 API |
| 05 | Tick 起日早於最近交易日 | 拒絕 |
| 06 | 圖表 interval `1d` | 讀 `bars/{id}/1d` |
| 07 | 只啟動看盤 session | `IsRuntimeActive` 仍為 false |
