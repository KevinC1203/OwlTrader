# 富邦期貨行情整合（Fubon Market Data）

狀態：**Approved v1.0**（參考實作）  
核心行情規則：[REQ-001](../requirements/REQ-001-market-data.md)  
對應專案：`QuantTrading.Adapters.Fubon`（Live：`FubonNeoMarketDataClient` WebSocket `trades`/`books`；看盤目錄／回補：`FubonNeoQuoteGateway`；帳務：`FubonNeoBrokerQueries`）

證券行情見 [fubon-stock-market-data.md](fubon-stock-market-data.md)。選擇權歷史 K 使用 `futopt.historical.candles`（SDK ≥ 2.5.0，需 `strikePrice`＋`callPut`）。

## 1. 協定與訂閱

- WebSocket 通道：`trades`、`books`、`candles`、`aggregates`。
- 日盤與夜盤 **分開訂閱**（`afterHours`）。
- 試撮（`isTrial = true`）須使用連線 v1.1、SDK v2.2.9 以上；試撮不得進入 K 線、訊號、撮合、風控參考價。

## 2. 速率與連線限制

| 項目 | 限制 |
|---|---|
| 訂閱數 | 300 |
| 連線數 | 7 |
| 日內／快照 | 300 次／分 |
| 歷史請求 | 60 次／分 |

adapter 須宣告 `reportedRateLimits`；本地須先節流。

## 3. 序列與缺口（adapter 行為）

capability：`supportsSequenceGapDetection=true`（富邦整合預期開啟）。

| 主題 | 政策 |
|---|---|
| `serial` 唯一範圍／是否連號 | adapter 依文件與實測解讀；缺口時發佈 `MarketDataGap`（或等價系統事件），核心標記不完整 |
| `total.tradeVolume` 漏筆偵測 | 若 vendor 欄位可靠則用於輔助偵測；否則僅依 serial／重連補訂閱策略 |
| 斷線重連 | 重新訂閱；缺口期間不得靜默接續（REQ-001） |

## 4. K 線與時間

- 系統 `runtime.barTimestampConvention` 固定為 **`open`**（左閉右開，以 K 線起始時間標記）。
- 富邦官方 `candles` 時間欄位對照：adapter 轉為 Domain `ExchangeTime`／bar 歸屬時須與上項一致。
- 開收盤集合競價成交歸屬：依 REQ-001 AC；富邦欄位語意記錄於 VALIDATION。

## 5. 連續合約 1!／2!／3!

- **不得**作為系統回測權威資料來源（REQ-006）。
- 若研究使用，catalog 須標 `provenance=fubon-continuous`，且不得與 ADR-004 unadjusted roll 混用。
- 換月與調整方式僅在該出處路徑下有效；未在 VALIDATION 確認前不用於正式回測簽核。

## 6. VALIDATION（上線前檢核）

- VALIDATION: `serial` 連號假設已用實際商品驗證或已實作缺口告警。
- VALIDATION: 夜盤 `TradingDate` 與 REQ-001 AC-04 一致（次一交易日）。
- VALIDATION: 官方 K 線時間戳與 `barTimestampConvention=open` 轉換抽樣通過。
- VALIDATION: 集合競價成交歸屬抽樣通過。

完成行情相關項後，連同 [fubon-execution.md](fubon-execution.md) 檢核，方可設 `integration.fubon.verified=true`。