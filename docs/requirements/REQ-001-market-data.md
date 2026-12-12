# REQ-001 行情資料

狀態：**Approved v1.0**  
通用規則：依 [`docs/README.md`](../README.md)  
Adapter 契約： [REQ-011](REQ-011-broker-adapters.md)  
參考整合： [fubon-market-data.md](../integrations/fubon-market-data.md)

## 1. 來源與正規化

行情由已註冊之 `IDataClient`（REQ-011）提供。Adapter 將 vendor 訊息轉為下列 **內部成交事件**；核心不依賴特定 WebSocket 通道名稱。

| 欄位 | 規則 |
|---|---|
| Instrument | 商品 + 到期月（`InstrumentId`；代號對照見 REQ-000 `BrokerSymbols`） |
| Price / Size | decimal / int |
| ExchangeTime | 來源時間戳，存 UTC |
| ReceiveTime | 本機接收時間 |
| Serial | 來源流水號（語意由 integration 定義） |
| Session / TradingDate | 日盤或夜盤；夜盤歸次一交易日 |
| IsTrial | 試撮旗標 |

## 2. 規則

- 一則訊息的 trades 若為陣列，逐筆處理。
- 試撮（`IsTrial = true`）不得進入 K 線、訊號、撮合、風控參考價（各 integration 標註協定需求）。
- 交易時段取自商品規格（REQ-000）；交易日由 **TradingCalendar** 決定，不以自然日加一推算。
- 1 分 K：左閉右開，以 **K 線起始時間**標記（`runtime.barTimestampConvention` = `open`，見設定範本）。
- 開收盤集合競價成交歸屬須與 bar 政策一致；vendor 欄位對照寫於 integration VALIDATION。
- 無成交不補 K。
- 成交與回報相關事件不得丟棄；五檔可只保留最新。
- 斷線重連後重新訂閱；缺口期間標記為不完整，不得靜默接續。
- 行情逾 `runtime.marketDataMaxStalenessSeconds` 未更新視為過期，通知風控（REQ-004）。該鍵啟動時必填，無程式預設值。
- Adapter 若宣告 `supportsSequenceGapDetection=true`，偵測到缺口須發佈 `MarketDataGap` 或等價系統事件（REQ-011）。

## 3. 速率限制

Vendor 速率限制由各 integration 記錄；adapter 填入 `reportedRateLimits` 並在本地先節流。

## 4. 驗收標準

| AC | 輸入 | 預期 |
|---|---|---|
| 01 | 09:00:00 價 100 量 1、09:00:59 價 102 量 2 | 09:00 K：O100 H102 L100 C102 V3 |
| 02 | 09:01:00.000 的成交 | 歸 09:01 K |
| 03 | 試撮價 999 | K 線與最新價不變 |
| 04 | 週五夜盤成交（次週一為交易日） | TradingDate = 週一 |
| 05 | 斷線後重連 | 重新訂閱，缺口有標記 |